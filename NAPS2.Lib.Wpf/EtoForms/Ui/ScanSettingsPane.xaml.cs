using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NAPS2.EtoForms.Desktop;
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
    private readonly ImageListActions _imageActions;
    private CancellationTokenSource? _discovery;
    private bool _scanning;
    private bool _saving;

    public ScanSettingsPane(WpfDesktopForm owner, IScanPerformer scanPerformer, IDesktopScanController scanController,
        ImageListActions imageActions)
    {
        _owner = owner;
        _scanPerformer = scanPerformer;
        _scanController = scanController;
        _imageActions = imageActions;
        InitializeComponent();

        var defaults = owner.Config.DefaultProfileSettings();
        SetChoices(SourceChoice, defaults.PaperSource,
            new("Flatbed", ScanSource.Glass), new("Feeder", ScanSource.Feeder), new("Duplex feeder", ScanSource.Duplex));
        SourceChoice.SelectionChanged += (_, _) => UpdateScanControls();
        SetChoices(ColorChoice, defaults.BitDepth,
            new("Color", ScanBitDepth.C24Bit), new("Grayscale", ScanBitDepth.Grayscale),
            new("Black and white", ScanBitDepth.BlackWhite));
        SetChoices(ResolutionChoice, owner.Config.Get(c => c.OpenScanResolutionDpi),
            [.. Enum.GetValues<ScanDpi>().Select(value => value.ToIntDpi())
                .Select(dpi => new Choice<int>(dpi == 300 ? "300 (Default)" : $"{dpi}", dpi))]);
        ResolutionChoice.SelectionChanged += (_, _) =>
            owner.Config.User.Set(c => c.OpenScanResolutionDpi, Selected<int>(ResolutionChoice));
        SetChoices(SizeChoice, defaults.PageSize,
            [.. Enum.GetValues<ScanPageSize>().Where(size => size.PageDimensions() != null || size == defaults.PageSize)
                .Select(size => new Choice<ScanPageSize>(size.Description(), size))]);

        FormatChoice.ItemsSource = Formats;
        FormatChoice.DisplayMemberPath = nameof(FileFormat.Name);
        FormatChoice.SelectedItem =
            Formats.FirstOrDefault(f => f.Extension == owner.Config.Get(c => c.OpenScanFileExtension)) ?? Formats[0];
        FormatChoice.SelectionChanged += (_, _) =>
            owner.Config.User.Set(c => c.OpenScanFileExtension, ((FileFormat) FormatChoice.SelectedItem).Extension);

        UpdateFolderLabel();
        UpdateScanControls();
        owner.Closed += (_, _) => _discovery?.Cancel();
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
        }
        finally
        {
            _discovery = null;
            UpdateScanControls();
        }
    }

    private async void ScanClicked(object sender, RoutedEventArgs e)
    {
        if (_scanning || Scanner.SelectedItem is not ScanDevice device)
        {
            return;
        }
        _scanning = true;
        UpdateScanControls();
        try
        {
            var profile = _owner.Config.DefaultProfileSettings().Clone();
            profile.DriverName = device.Driver.ToString().ToLowerInvariant();
            profile.Device = ScanProfileDevice.FromScanDevice(device);
            profile.UseNativeUI = false;
            profile.PaperSource = Selected<ScanSource>(SourceChoice);
            profile.BitDepth = Selected<ScanBitDepth>(ColorChoice);
            profile.Resolution.Dpi = Selected<int>(ResolutionChoice);
            profile.PageSize = Selected<ScanPageSize>(SizeChoice);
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
        ScanButton.IsEnabled = idle && Scanner.SelectedItem != null;
        ScanButton.Content = _scanning ? "Scanning…" :
            Selected<ScanSource>(SourceChoice) == ScanSource.Glass ? "Scan page" : "Scan pages";
    }

    private void ScannerChanged(object sender, SelectionChangedEventArgs e) => UpdateScanControls();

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

    public async Task SavePages()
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
                await _imageActions.SaveAndCloseAll(dialog.FileName);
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
