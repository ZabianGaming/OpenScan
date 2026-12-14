using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NAPS2.EtoForms.Desktop;
using NAPS2.ImportExport;
using NAPS2.Scan;

namespace NAPS2.EtoForms.Ui;

internal partial class ScanSettingsPane : UserControl
{
    private static readonly FileFormat[] Formats =
    [
        new("PDF", ".pdf"), new("JPEG", ".jpg"), new("PNG", ".png"), new("TIFF", ".tiff")
    ];

    private readonly WpfDesktopForm _owner;
    private readonly IScanPerformer _scanPerformer;
    private readonly IDesktopScanController _scanController;
    private readonly DeviceCapsCache _deviceCapsCache;
    private readonly ImageListActions _imageActions;
    private readonly ScanProfile _defaults;
    private CancellationTokenSource? _discovery;
    private ScanCaps? _caps;
    private int _capsRequest;
    private bool _loadingCaps;
    private bool _updatingChoices;
    private ScanSource _preferredSource;
    private ScanBitDepth _preferredColor;
    private ScanPageSize _preferredSize;
    private PageDimensions? _fullScanArea;
    private bool _scanning;
    private bool _saving;

    public ScanSettingsPane(WpfDesktopForm owner, IScanPerformer scanPerformer, IDesktopScanController scanController,
        DeviceCapsCache deviceCapsCache, ImageListActions imageActions)
    {
        _owner = owner;
        _scanPerformer = scanPerformer;
        _scanController = scanController;
        _deviceCapsCache = deviceCapsCache;
        _imageActions = imageActions;
        _defaults = owner.Config.DefaultProfileSettings();
        _preferredSource = _defaults.PaperSource;
        _preferredColor = _defaults.BitDepth;
        _preferredSize = _defaults.PageSize;
        InitializeComponent();

        UpdateSources();
        SourceChoice.SelectionChanged += (_, _) =>
        {
            if (_updatingChoices || SourceChoice.SelectedItem is not Choice<ScanSource> choice) return;
            _preferredSource = choice.Value;
            UpdateSourceChoices();
            UpdateScanControls();
        };
        ColorChoice.SelectionChanged += (_, _) =>
        {
            if (!_updatingChoices && ColorChoice.SelectedItem is Choice<ScanBitDepth> choice)
                _preferredColor = choice.Value;
        };
        SizeChoice.SelectionChanged += (_, _) =>
        {
            if (!_updatingChoices && SizeChoice.SelectedItem is Choice<ScanPageSize> choice)
                _preferredSize = choice.Value;
        };
        ResolutionChoice.SelectionChanged += (_, _) =>
        {
            if (!_updatingChoices && ResolutionChoice.SelectedItem is Choice<int> choice)
                owner.Config.User.Set(c => c.OpenScanResolutionDpi, choice.Value);
        };

        FormatChoice.ItemsSource = Formats;
        FormatChoice.DisplayMemberPath = nameof(FileFormat.Name);
        FormatChoice.SelectedItem =
            Formats.FirstOrDefault(f => f.Extension == owner.Config.Get(c => c.OpenScanFileExtension)) ?? Formats[0];
        FormatChoice.SelectionChanged += (_, _) =>
            owner.Config.User.Set(c => c.OpenScanFileExtension, ((FileFormat) FormatChoice.SelectedItem).Extension);

        UpdateFolderLabel();
        UpdateScanControls();
        owner.Closed += (_, _) =>
        {
            _discovery?.Cancel();
            _capsRequest++;
        };
    }

    public void ApplyTheme(bool dark, Brush foreground)
    {
        Foreground = foreground;
        Resources["ScanPaneBackground"] = BrushAt(dark ? 0x222630 : 0xf1f3f8);
        Resources["ScanPaneDivider"] = BrushAt(dark ? 0x393f4e : 0xd7dce8);
    }

    private static Brush BrushAt(int rgb) =>
        new SolidColorBrush(Color.FromRgb((byte) (rgb >> 16), (byte) (rgb >> 8), (byte) rgb));

    public async Task RefreshScanners()
    {
        if (_discovery != null || _scanning)
        {
            return;
        }
        var selected = (ScanDevice?) Scanner.SelectedItem;
        using var discovery = new CancellationTokenSource();
        _discovery = discovery;
        _capsRequest++;
        _loadingCaps = false;
        ScannerStatus.Text = "Looking for Windows scanners…";
        ScannerStatus.Visibility = Visibility.Visible;
        UpdateScanControls();
        try
        {
            var profile = new ScanProfile { DriverName = "wia" };
            var devices = new List<ScanDevice>();
            await foreach (var device in _scanPerformer.GetDevices(profile, discovery.Token))
            {
                devices.Add(device);
            }
            if (discovery.IsCancellationRequested)
            {
                return;
            }
            Scanner.ItemsSource = devices;
            Scanner.SelectedItem = devices.FirstOrDefault(d => d.ID == selected?.ID) ?? devices.FirstOrDefault();
            ScannerStatus.Text = devices.Count == 0 ? "No Windows scanner found. Connect one and select Refresh." : "";
            ScannerStatus.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (discovery.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.ErrorException("Error discovering Windows scanners", ex);
            ScannerStatus.Text = "Scanner discovery failed. Select Refresh to try again.";
            return;
        }
        finally
        {
            _discovery = null;
            UpdateScanControls();
        }
        if (!discovery.IsCancellationRequested && Scanner.SelectedItem is ScanDevice selectedDevice)
        {
            await LoadCapabilities(selectedDevice);
        }
    }

    private async Task LoadCapabilities(ScanDevice device)
    {
        int request = ++_capsRequest;
        _loadingCaps = true;
        ScannerStatus.Text = "Checking scanner settings…";
        ScannerStatus.Visibility = Visibility.Visible;
        UpdateScanControls();
        var caps = await _deviceCapsCache.QueryCaps(CreateProfile(device));
        if (request != _capsRequest) return;

        _caps = caps;
        UpdateSources();
        _loadingCaps = false;
        ScannerStatus.Visibility = Visibility.Collapsed;
        UpdateScanControls();
    }

    private ScanProfile CreateProfile(ScanDevice device)
    {
        var profile = _defaults.Clone();
        profile.DriverName = device.Driver.ToString().ToLowerInvariant();
        profile.Device = ScanProfileDevice.FromScanDevice(device);
        profile.UseNativeUI = false;
        return profile;
    }

    private void UpdateSources()
    {
        var caps = _caps?.PaperSourceCaps;
        Choice<ScanSource>[] choices =
        [
            new("Flatbed", ScanSource.Glass),
            new("Feeder", ScanSource.Feeder),
            new("Duplex feeder", ScanSource.Duplex)
        ];
        var supported = choices.Where(choice => choice.Value switch
        {
            ScanSource.Glass => caps?.SupportsFlatbed != false,
            ScanSource.Feeder => caps?.SupportsFeeder != false,
            _ => caps?.SupportsDuplex != false
        }).ToArray();
        _updatingChoices = true;
        SetChoices(SourceChoice, _preferredSource, supported.Length > 0 ? supported : choices);
        UpdateSourceChoices();
    }

    private void UpdateSourceChoices()
    {
        _updatingChoices = true;
        try
        {
            var caps = Selected<ScanSource>(SourceChoice) switch
            {
                ScanSource.Glass => _caps?.FlatbedCaps,
                ScanSource.Feeder => _caps?.FeederCaps,
                _ => _caps?.DuplexCaps
            };
            var depth = caps?.BitDepthCaps;
            Choice<ScanBitDepth>[] colors =
            [
                new("Color", ScanBitDepth.C24Bit),
                new("Grayscale", ScanBitDepth.Grayscale),
                new("Black and white", ScanBitDepth.BlackWhite)
            ];
            var supportedColors = colors.Where(choice => choice.Value switch
            {
                ScanBitDepth.C24Bit => depth?.SupportsColor != false,
                ScanBitDepth.Grayscale => depth?.SupportsGrayscale != false,
                _ => depth?.SupportsBlackAndWhite != false
            }).ToArray();
            SetChoices(ColorChoice, _preferredColor, supportedColors.Length > 0 ? supportedColors : colors);

            int preferredDpi = _owner.Config.Get(c => c.OpenScanResolutionDpi);
            var dpiCaps = caps?.DpiCaps;
            var resolutions = (dpiCaps?.CommonValues?.Where(dpi => dpi > 0) ?? []).ToList();
            if (resolutions.Count == 0)
            {
                resolutions.AddRange(Enum.GetValues<ScanDpi>().Select(value => value.ToIntDpi()));
            }
            else if (dpiCaps?.Values?.Contains(preferredDpi) == true)
            {
                resolutions.Add(preferredDpi);
            }
            int bestDpi = resolutions.MinBy(dpi => Math.Abs((long) dpi - preferredDpi));
            SetChoices(ResolutionChoice, bestDpi,
                [.. resolutions.Distinct().Order().Select(dpi => new Choice<int>(dpi == 300 ? "300 (Default)" : $"{dpi}", dpi))]);

            var pageCaps = caps?.PageSizeCaps;
            var sizes = Enum.GetValues<ScanPageSize>().Where(size =>
            {
                var dimensions = size == ScanPageSize.Custom && _defaults.PageSize == size
                    ? _defaults.CustomPageSize : size.PageDimensions();
                return dimensions != null && pageCaps?.Fits(dimensions.ToPageSize()) != false;
            }).Select(size => new Choice<ScanPageSize>(size.Description(), size)).ToArray();
            _fullScanArea = sizes.Length == 0 && pageCaps?.ScanArea is { } area
                ? new PageDimensions
                {
                    Width = area.WidthInInches, Height = area.HeightInInches, Unit = LocalizedPageSizeUnit.Inch
                }
                : null;
            SetChoices(SizeChoice, _preferredSize,
                sizes.Length > 0 ? sizes : [new("Full scan area", ScanPageSize.Custom)]);
        }
        finally
        {
            _updatingChoices = false;
        }
    }

    private async void ScanClicked(object sender, RoutedEventArgs e)
    {
        if (!ScanButton.IsEnabled || Scanner.SelectedItem is not ScanDevice device)
        {
            return;
        }
        _scanning = true;
        UpdateScanControls();
        try
        {
            var profile = CreateProfile(device);
            profile.PaperSource = Selected<ScanSource>(SourceChoice);
            profile.BitDepth = Selected<ScanBitDepth>(ColorChoice);
            profile.Resolution.Dpi = Selected<int>(ResolutionChoice);
            profile.PageSize = Selected<ScanPageSize>(SizeChoice);
            profile.CustomPageSize = _fullScanArea ?? profile.CustomPageSize;
            await _scanController.ScanOnce(profile);
        }
        catch (Exception ex)
        {
            Log.ErrorException("Error starting a scan", ex);
            MessageDialog.Show(_owner, ex.Message, "Could not scan", Eto.Forms.MessageBoxType.Error);
        }
        finally
        {
            _scanning = false;
            UpdateScanControls();
        }
    }

    private void UpdateScanControls()
    {
        bool idle = !_scanning && _discovery == null;
        RefreshButton.IsEnabled = idle;
        Scanner.IsEnabled = idle && Scanner.HasItems;
        SourceChoice.IsEnabled = ColorChoice.IsEnabled = ResolutionChoice.IsEnabled = SizeChoice.IsEnabled =
            idle && !_loadingCaps;
        ScanButton.IsEnabled = idle && !_loadingCaps && Scanner.SelectedItem != null;
        ScanButton.Content = _scanning ? "Scanning…" :
            Selected<ScanSource>(SourceChoice) == ScanSource.Glass ? "Scan page" : "Scan pages";
    }

    private async void ScannerChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateScanControls();
        if (_discovery == null && Scanner.SelectedItem is ScanDevice device)
        {
            await LoadCapabilities(device);
        }
    }

    private async void RefreshClicked(object sender, RoutedEventArgs e) => await RefreshScanners();

    private void ToggleDetails(object sender, RoutedEventArgs e)
    {
        bool expanded = MoreButton.IsChecked == true;
        Details.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.Content = expanded ? "Show less" : "Show more";
    }

    private string SaveFolder => _owner.Config.Get(c => c.OpenScanSaveFolder) ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Scans");

    private void UpdateFolderLabel()
    {
        FolderButton.Content = new TextBlock
        {
            Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(SaveFolder)) is { Length: > 0 } name
                ? name : SaveFolder,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        FolderButton.ToolTip = SaveFolder;
    }

    private void ChooseFolderClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose where to save scans" };
        if (Directory.Exists(SaveFolder))
        {
            dialog.InitialDirectory = SaveFolder;
        }
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            _owner.Config.User.Set(c => c.OpenScanSaveFolder, dialog.FolderName);
            UpdateFolderLabel();
        }
    }

    public enum SaveMode { SaveAs, SaveAndClose, QuickSave }

    public async Task SavePages(SaveMode mode)
    {
        if (_saving)
        {
            return;
        }
        _saving = true;
        try
        {
            var format = (FileFormat) FormatChoice.SelectedItem;
            string folder = SaveFolder;
            if (mode == SaveMode.QuickSave)
            {
                Directory.CreateDirectory(folder);
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
                await _imageActions.SaveAndCloseAll(Path.Combine(folder, $"Scan_{timestamp}{format.Extension}"),
                    OverwriteMode.Never);
                return;
            }
            if (Directory.Exists(folder) || _owner.Config.Get(c => c.OpenScanSaveFolder) == null)
            {
                Directory.CreateDirectory(folder);
            }
            var dialog = new SaveFileDialog
            {
                Title = "Save scanned pages",
                FileName = "Scan",
                InitialDirectory = Directory.Exists(folder) ? folder : "",
                DefaultExt = format.Extension,
                Filter = $"{format.Name} (*{format.Extension})|*{format.Extension}",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                if (!string.Equals(Path.GetExtension(dialog.FileName), format.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    MessageDialog.Show(_owner, $"Use the {format.Extension} extension for {format.Name} files.",
                        "File type does not match", Eto.Forms.MessageBoxType.Warning);
                    return;
                }
                if (mode == SaveMode.SaveAndClose)
                    await _imageActions.SaveAndCloseAll(dialog.FileName);
                else
                    await _imageActions.SaveAllWithoutClosing(dialog.FileName);
            }
        }
        catch (Exception ex)
        {
            Log.ErrorException("Error saving scanned pages", ex);
            MessageDialog.Show(_owner, ex.Message, "Could not save", Eto.Forms.MessageBoxType.Error);
        }
        finally
        {
            _saving = false;
        }
    }

    private static void SetChoices<T>(ComboBox combo, T defaultValue, params Choice<T>[] choices)
    {
        combo.DisplayMemberPath = nameof(Choice<T>.Label);
        combo.ItemsSource = choices;
        combo.SelectedItem = choices.FirstOrDefault(choice => EqualityComparer<T>.Default.Equals(choice.Value, defaultValue))
            ?? choices[0];
    }

    private static T Selected<T>(ComboBox combo) => ((Choice<T>) combo.SelectedItem).Value;

    private sealed record Choice<T>(string Label, T Value);
    private sealed record FileFormat(string Name, string Extension);
}
