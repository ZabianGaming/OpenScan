using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Eto.Forms;
using Eto.Wpf;
using NAPS2.EtoForms.Desktop;
using NAPS2.EtoForms.Layout;
using NAPS2.EtoForms.Notifications;
using NAPS2.EtoForms.Widgets;
using NAPS2.EtoForms.Wpf;
using NAPS2.Scan;
using Button = System.Windows.Controls.Button;
using Command = Eto.Forms.Command;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using Separator = System.Windows.Controls.Separator;
using ToggleButton = System.Windows.Controls.Primitives.ToggleButton;
using ToolBar = System.Windows.Controls.ToolBar;

namespace NAPS2.EtoForms.Ui;

public class WpfDesktopForm : DesktopForm
{
    private readonly WpfToolbarFormatter _toolbarFormatter = new();
    private readonly Dictionary<DesktopToolbarMenuType, (FrameworkElement target, ContextMenu menu)> _menus = new();
    private readonly ToolBar _profilesToolBar = new();
    private readonly ToolBarTray _toolbarTray = new() { Background = Brushes.Transparent };
    private readonly ToolBarTray _profilesToolbarTray = new() { Background = Brushes.Transparent };
    private readonly Border _toolbarBorder = new();
    private readonly Border _profilesToolbarBorder = new() { Visibility = Visibility.Collapsed };
    private ContentControl _toolbarHolder = null!;
    private ToolBar _mainToolBar = null!;
    private readonly ScanSettingsPane? _scanPane;
    private readonly LayoutVisibility _hasPages = new(false);
    private readonly LayoutVisibility _hasMultiplePages = new(false);
    private readonly LayoutVisibility _singlePageMode = new(false);
    private bool _showFullToolbar;

    public WpfDesktopForm(
        Naps2Config config,
        DesktopKeyboardShortcuts keyboardShortcuts,
        NotificationManager notificationManager,
        CultureHelper cultureHelper,
        ColorScheme colorScheme,
        IProfileManager profileManager,
        UiImageList imageList,
        ThumbnailController thumbnailController,
        UiThumbnailProvider thumbnailProvider,
        DesktopController desktopController,
        IDesktopScanController desktopScanController,
        ImageListActions imageListActions,
        ImageListViewBehavior imageListViewBehavior,
        DesktopFormProvider desktopFormProvider,
        IDesktopSubFormController desktopSubFormController,
        Lazy<DesktopCommands> commands,
        Sidebar sidebar,
        IIconProvider iconProvider,
        EditWithController editWithController,
        PreviewPane previewPane,
        IScanPerformer scanPerformer, DeviceCapsCache deviceCapsCache)
        : base(config, keyboardShortcuts, notificationManager, cultureHelper, colorScheme, profileManager, imageList,
            thumbnailController, thumbnailProvider, desktopController, desktopScanController, imageListActions,
            imageListViewBehavior, desktopFormProvider, desktopSubFormController, commands, sidebar, iconProvider,
            editWithController, previewPane)
    {
        if (!config.Get(c => c.NoUserProfiles) && !config.Get(c => c.LockUnspecifiedDevices))
        {
            _scanPane = new ScanSettingsPane(this, scanPerformer, desktopScanController, deviceCapsCache, imageListActions);
            _scanPane.ImportButton.BindCommand(Commands.Import);
            _scanPane.ToolsButton.Click += (_, _) => ShowScanTools();
        }
        this.ToNative().SizeChanged += (_, e) =>
        {
            if (_toolbarTray.Orientation == Orientation.Horizontal ? e.WidthChanged : e.HeightChanged)
            {
                _toolbarFormatter.RelayoutToolbar(_mainToolBar);
            }
        };
        Load += (_, _) =>
        {
            colorScheme.ColorSchemeChanged += ColorSchemeChanged;
            System.Windows.Application.Current.SessionEnding += SessionEnding;
        };
        UnLoad += (_, _) =>
        {
            colorScheme.ColorSchemeChanged -= ColorSchemeChanged;
            System.Windows.Application.Current.SessionEnding -= SessionEnding;
        };
        UpdateColors();
    }

    private WpfListView<UiImage> WpfListView => (WpfListView<UiImage>) _listView;

    private void ColorSchemeChanged(object? sender, EventArgs e) => this.ToNative().Dispatcher.Invoke(UpdateColors);

    private void UpdateColors()
    {
        _toolbarBorder.BorderBrush = _profilesToolbarBorder.BorderBrush = _colorScheme.SeparatorColor.ToWpfBrush();
        _scanPane?.ApplyTheme(_colorScheme.DarkMode, _colorScheme.ForegroundColor.ToWpfBrush());
    }

    protected override void BuildLayout()
    {
        base.BuildLayout();
        if (_scanPane != null)
        {
            FormStateController.DefaultClientSize = new Eto.Drawing.Size(1080, 760);
            MinimumSize = new Eto.Drawing.Size(690, 400);
        }
    }

    protected override LayoutElement BuildSidebarLayout(LayoutElement mainContent)
    {
        if (_scanPane == null)
        {
            return base.BuildSidebarLayout(mainContent);
        }

        var actions = new DockPanel { Margin = new Thickness(12, 6, 12, 6) };
        var saves = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3)
        };
        DockPanel.SetDock(saves, Dock.Top);
        actions.Children.Add(saves);
        AddSave("Quick Save", ScanSettingsPane.SaveMode.QuickSave,
            "Save to the scans folder with a date-based filename");
        AddSave("Save as", ScanSettingsPane.SaveMode.SaveAs, "Save a copy and keep editing this scan");
        AddSave("Save and close", ScanSettingsPane.SaveMode.SaveAndClose, "Save and clear the workspace");

        var tools = new ToolBar { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        var toolSpacing = new Thickness(0, 0, 4, 0);
        ToolBarTray.SetIsLocked(tools, true);
        tools.BindEnabled(Commands.ImageMenu);
        actions.Children.Add(tools);
        AddTool(Commands.Crop, label: Commands.Crop.ToolBarText, editorType: typeof(CropEditor));
        AddTool(Commands.RotateLeft);
        AddTool(Commands.RotateRight);
        AddTool(Commands.BrightCont, editorType: typeof(BrightContEditor));
        AddTool(Commands.HueSat, editorType: typeof(HueSatEditor));
        AddTool(Commands.DocumentCorrection);
        AddTool(Commands.Undo);
        AddTool(Commands.Redo);
        AddTool(Commands.Delete);

        var more = new Button
        {
            Content = "More ▾", MinHeight = 32, ToolTip = "More editing tools",
            Margin = toolSpacing, Padding = new Thickness(6, 0, 6, 0),
            Template = XamlTemplates.ToolBarButtonTemplate, FocusVisualStyle = XamlTemplates.InsetFocusVisualStyle
        };
        AutomationProperties.SetName(more, "More editing tools");
        tools.Items.Add(more);
        var moreMenu = new MenuProvider()
            .Append(Commands.Deskew)
            .Append(Commands.Flip)
            .Append(Commands.CustomRotate)
            .Append(Commands.BlackWhite)
            .Append(Commands.Sharpen)
            .Append(Commands.Compress)
            .Append(Commands.Split)
            .Append(Commands.Combine)
            .Append(Commands.ResetImage)
            .ToWpfContextMenu(this);
        more.Click += (_, _) => ShowMenu(more, moreMenu);

        AddTool(PreviewPane.ZoomWindowCommand, label: "Fit", singlePageOnly: true);
        AddTool(PreviewPane.ZoomOutCommand, singlePageOnly: true);
        AddTool(PreviewPane.ZoomInCommand, singlePageOnly: true);

        return L.Row(
            _scanPane.ToEto().Width(328),
            L.Column(actions.ToEto().Height(84).Visible(_hasPages), mainContent).Spacing(0).Scale()
        ).Spacing(0);

        void AddSave(string label, ScanSettingsPane.SaveMode mode, string tooltip)
        {
            var button = new Button
            {
                Content = label, MinHeight = 32, Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 0), ToolTip = tooltip
            };
            PreviewPane.ActiveEditorChanged += (_, _) => button.IsEnabled = PreviewPane.ActiveEditorType == null;
            button.Click += async (_, _) => await _scanPane.SavePages(mode);
            saves.Children.Add(button);
        }

        void AddTool(ActionCommand command, string? label = null, bool singlePageOnly = false, Type? editorType = null)
        {
            var icon = new Image { Width = 16, Height = 16 };
            SetIcon(icon, scale => command.GetIconImage(IconScenario.SmallToolbar, scale));
            ButtonBase button;
            if (editorType == null)
            {
                button = new Button { Template = XamlTemplates.ToolBarButtonTemplate };
                button.BindCommand(command);
            }
            else
            {
                var toggle = new ToggleButton
                {
                    Template = XamlTemplates.ToolBarToggleButtonTemplate
                };
                AutomationProperties.SetName(toggle, command.ToolBarText);
                toggle.BindEnabled(command);
                void UpdateChecked() => toggle.IsChecked = PreviewPane.ActiveEditorType == editorType;
                PreviewPane.ActiveEditorChanged += (_, _) => UpdateChecked();
                toggle.Click += (_, _) =>
                {
                    if (PreviewPane.ActiveEditorType == editorType)
                    {
                        PreviewPane.CancelActiveEdit();
                    }
                    else
                    {
                        command.Execute();
                    }
                    UpdateChecked();
                };
                button = toggle;
            }
            button.Content = label != null
                ? new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children = { icon, new TextBlock { Text = label, Margin = new Thickness(6, 0, 0, 0) } }
                }
                : icon;
            button.MinHeight = button.MinWidth = 32;
            button.Margin = toolSpacing;
            button.Padding = new Thickness(6, 0, 6, 0);
            button.ToolTip = command.ToolBarText;
            button.FocusVisualStyle = XamlTemplates.InsetFocusVisualStyle;
            if (singlePageOnly)
            {
                button.Visibility = Visibility.Collapsed;
                _singlePageMode.IsVisibleChanged += (_, _) =>
                    button.Visibility = _singlePageMode.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            }
            tools.Items.Add(button);
        }
    }

    protected override LayoutElement BuildPageWorkspace(LayoutControl thumbnails, LayoutColumn floatingControls)
    {
        if (_scanPane == null)
        {
            return base.BuildPageWorkspace(thumbnails, floatingControls);
        }

        var pages = L.Column(thumbnails.Scale()).Visible(!_singlePageMode).Scale();
        var workspace = L.RightPanel(pages, PreviewPane.CreateView(this, false, _singlePageMode))
            .SizeConfig(() => Config.Get(c => c.PreviewPaneWidth),
                width => Config.User.Set(c => c.PreviewPaneWidth, width),
                PreviewPane.MinWidth, Sidebar.MIN_CONTENT_WIDTH)
            .MaxShownFraction(0.5);
        return L.Overlay(workspace, floatingControls).Scale();
    }

    private void ShowScanTools()
    {
        var toggleToolbar = new ActionCommand(() =>
        {
            _showFullToolbar = !_showFullToolbar;
            PlaceToolbars();
            LayoutController.Invalidate();
        }) { MenuText = _showFullToolbar ? "Hide full toolbar" : "Show full toolbar" };
        var menu = new MenuProvider()
            .Append(Commands.Profiles)
            .Append(Commands.BatchScan)
            .Append(Commands.Ocr)
            .Append(Commands.PdfSettings)
            .Append(Commands.ImageSettings)
            .Separator()
            .Append(Commands.Settings)
            .Append(Commands.CheckForUpdates)
            .Append(Commands.About)
            .Separator()
            .Append(toggleToolbar);
        ShowMenu(_scanPane!.ToolsButton, menu.ToWpfContextMenu(this));
    }

    protected override LayoutElement GetControlButtons() =>
        _scanPane == null ? base.GetControlButtons() : L.Row(GetZoomButtons()).Visible(_hasMultiplePages);

    protected override void UpdateTitle(ScanProfile? defaultProfile) => Title = "OpenScan";

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        PlaceToolbars();
        // Separator between the sidebar and the listview
        WpfListView.NativeControl.BorderThickness = new Thickness(1, 0, 0, 0);
        if (_scanPane == null)
        {
            WpfListView.NativeControl.Focus();
        }
        else
        {
            ImageList.ImagesUpdated += WorkspaceImagesUpdated;
            UpdateWorkspace();
            _scanPane.ToolsButton.Focus();
        }
    }

    private void WorkspaceImagesUpdated(object? sender, ImageListEventArgs e) =>
        Invoker.Current.InvokeDispatch(UpdateWorkspace);

    private void UpdateWorkspace()
    {
        var images = ImageList.Images;
        bool wasSinglePage = _singlePageMode.IsVisible;
        _hasPages.IsVisible = images.Count > 0;
        _hasMultiplePages.IsVisible = images.Count > 1;
        _singlePageMode.IsVisible = images.Count == 1;

        if (_singlePageMode.IsVisible)
        {
            var page = images[0];
            if (!ImageList.Selection.Contains(page))
            {
                ImageList.UpdateSelection(ListSelection.Of(page));
            }
            if (PreviewPane.CurrentImage != page)
            {
                PreviewPane.Show(page);
            }
        }
        else if (wasSinglePage)
        {
            PreviewPane.Hide();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        ImageList.ImagesUpdated -= WorkspaceImagesUpdated;
        base.OnClosed(e);
    }

    protected override void OnLoadComplete(EventArgs e)
    {
        // Lay out the toolbar before the form is rendered so it doesn't visibly change
        _toolbarFormatter.RelayoutToolbar(_mainToolBar);
        base.OnLoadComplete(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        this.ToNative().SizeToContent = SizeToContent.Manual;
        if (_scanPane != null)
        {
            _ = _scanPane.RefreshScanners();
        }
    }

    // The entire app is being forced to close (e.g. for a system restart)
    private void SessionEnding(object? sender, SessionEndingCancelEventArgs e) => UserClosing = false;

    protected override void RecreateToolbarsAndMenus()
    {
        _toolbarFormatter.Clear();
        base.RecreateToolbarsAndMenus();
        _toolbarFormatter.RelayoutToolbar(_mainToolBar);
    }

    protected override void ConfigureToolbars()
    {
        _mainToolBar = (ToolBar) ToolBar.ControlObject;
        ToolBarTray.SetIsLocked(_profilesToolBar, true);

        // Eto puts the toolbar in a holder that's docked (to the top) in the window's DockPanel
        _toolbarHolder = (ContentControl) _mainToolBar.Parent;
        _toolbarHolder.Content = null;
        _toolbarTray.ToolBars.Add(_mainToolBar);
        _toolbarTray.ContextMenu = GetToolbarContextMenuProvider().ToWpfContextMenu(this);
        _toolbarBorder.Child = _toolbarTray;
        _toolbarHolder.Content = _toolbarBorder;

        // The profiles toolbar is docked separately, inside the main toolbar (i.e. later in the DockPanel)
        var dockPanel = (DockPanel) _toolbarHolder.Parent;
        _profilesToolbarTray.ToolBars.Add(_profilesToolBar);
        _profilesToolbarTray.ContextMenu = _toolbarTray.ContextMenu;
        _profilesToolbarBorder.Child = _profilesToolbarTray;
        dockPanel.Children.Insert(dockPanel.Children.IndexOf(_toolbarHolder) + 1, _profilesToolbarBorder);
    }

    public override void PlaceToolbars()
    {
        bool showFullToolbar = _scanPane == null || _showFullToolbar;
        _toolbarHolder.Visibility = showFullToolbar ? Visibility.Visible : Visibility.Collapsed;
        PlaceToolbar(_toolbarHolder, _toolbarTray, _toolbarBorder, ToolbarConfig.Get(c => c.DesktopToolStripDock));
        PlaceToolbar(_profilesToolbarBorder, _profilesToolbarTray, _profilesToolbarBorder,
            ToolbarConfig.Get(c => c.ProfilesToolStripDock));
        _profilesToolbarBorder.Visibility =
            showFullToolbar && ToolbarConfig.Get(c => c.ShowProfilesToolbar) ? Visibility.Visible : Visibility.Collapsed;
        if (showFullToolbar)
        {
            _toolbarFormatter.RelayoutToolbar(_mainToolBar);
        }
    }

    private static void PlaceToolbar(UIElement dockedElement, ToolBarTray tray, Border border, DockStyle dock)
    {
        DockPanel.SetDock(dockedElement, dock switch
        {
            DockStyle.Left => Dock.Left,
            DockStyle.Bottom => Dock.Bottom,
            DockStyle.Right => Dock.Right,
            _ => Dock.Top
        });
        tray.Orientation = dock is DockStyle.Left or DockStyle.Right
            ? Orientation.Vertical
            : Orientation.Horizontal;
        // Separator between the toolbar and the content
        border.BorderThickness = dock switch
        {
            DockStyle.Left => new Thickness(0, 0, 1, 0),
            DockStyle.Bottom => new Thickness(0, 1, 0, 0),
            DockStyle.Right => new Thickness(1, 0, 0, 0),
            _ => new Thickness(0, 0, 0, 1)
        };
    }

    public override void UpdateListView()
    {
        WpfListView.Update();
    }

    protected override void UpdateProfilesToolbar()
    {
        _profilesToolBar.Items.Clear();
        foreach (var profile in _profileManager.Profiles)
        {
            var (content, image, _) = _toolbarFormatter.CreateButtonContent(profile.DisplayName, false);
            SetIcon(image, scale => _iconProvider.GetIcon("control_play_blue", IconScenario.SmallToolbar, scale));
            var button = _toolbarFormatter.CreateProfileButton(content);
            button.Click += (_, _) => _desktopScanController.ScanWithProfile(profile);
            _profilesToolBar.Items.Add(button);
        }
    }

    protected override void SetThumbnailSpacing(int thumbnailSize, float scale)
    {
        const int MIN_PADDING = 6;
        const int MAX_PADDING = 66;
        // Linearly scale the padding with the thumbnail size
        int padding = MIN_PADDING + (MAX_PADDING - MIN_PADDING) * (thumbnailSize - ThumbnailSizes.MIN_SIZE) /
            (ThumbnailSizes.MAX_SIZE - ThumbnailSizes.MIN_SIZE);
        WpfListView.ItemMargin = new Thickness(padding / 2.0);
    }

    protected override void CreateToolbarButton(Command command)
    {
        var button = _toolbarFormatter.CreateLargeButton(CreateButtonContent(command, true));
        button.BindCommand(command);
        _mainToolBar.Items.Add(button);
    }

    protected override void CreateToolbarButtonWithMenu(Command command, DesktopToolbarMenuType menuType,
        MenuProvider menu)
    {
        // WPF has no split button, so we put a regular button next to a narrow dropdown button
        var mainButton = _toolbarFormatter.CreateLargeButton(
            CreateButtonContent(command, true), isSplit: true);
        mainButton.BindCommand(command);
        var arrowButton = _toolbarFormatter.CreateArrowButton();
        AutomationProperties.SetName(arrowButton, command.ToolBarText);
        var group = new System.Windows.Controls.Grid
        {
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            Children = { mainButton, arrowButton }
        };
        System.Windows.Controls.Grid.SetColumn(arrowButton, 1);
        var contextMenu = menu.ToWpfContextMenu(this);
        arrowButton.Click += (_, _) => ShowMenu(group, contextMenu);
        arrowButton.BindEnabled(command);
        _menus[menuType] = (group, contextMenu);
        _mainToolBar.Items.Add(group);
    }

    protected override void CreateToolbarMenu(Command command, MenuProvider menu)
    {
        var button = _toolbarFormatter.CreateLargeButton(CreateButtonContent(command, true));
        var contextMenu = menu.ToWpfContextMenu(this);
        if (command == Commands.LanguageMenu)
        {
            // There are too many languages to fit in one column on smaller screens
            contextMenu.Template = XamlTemplates.PanelContextMenuTemplate;
            contextMenu.ItemsPanel = XamlTemplates.ThreeColumnItemsPanel;
        }
        button.Click += (_, _) => ShowMenu(button, contextMenu);
        AutomationProperties.SetName(button, command.ToolBarText);
        button.BindEnabled(command);
        _mainToolBar.Items.Add(button);
    }

    protected override void CreateToolbarStackedButtons(Command command1, Command command2)
    {
        _mainToolBar.Items.Add(
            _toolbarFormatter.CreateStackedPanel(CreateStackedButton(command1), CreateStackedButton(command2)));
    }

    private Button CreateStackedButton(Command command)
    {
        var button = _toolbarFormatter.CreateStackedButton(CreateButtonContent(command, false));
        button.BindCommand(command);
        return button;
    }

    protected override void CreateToolbarSeparator()
    {
        _mainToolBar.Items.Add(new Separator());
    }

    public override void ShowToolbarMenu(DesktopToolbarMenuType menuType)
    {
        if (_menus.TryGetValue(menuType, out var menu))
        {
            ShowMenu(_scanPane != null && !_showFullToolbar ? _scanPane.ToolsButton : menu.target, menu.menu);
        }
    }

    private static void ShowMenu(FrameworkElement target, ContextMenu menu)
    {
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
        // Clicking the button while the menu is open should only close the menu, so while it's open, clicks go through
        // the button (closing the menu as with any outside click) instead of re-opening it
        target.IsHitTestVisible = false;
        menu.Closed += OnClosed;

        void OnClosed(object sender, RoutedEventArgs e)
        {
            target.IsHitTestVisible = true;
            menu.Closed -= OnClosed;
        }
    }

    private FrameworkElement CreateButtonContent(Command command, bool large)
    {
        var (content, image, label) = _toolbarFormatter.CreateButtonContent(command.ToolBarText, large);
        var actionCommand = (ActionCommand) command;
        SetIcon(image, scale => actionCommand.GetIconImage(large ? IconScenario.Toolbar : IconScenario.SmallToolbar, scale));
        actionCommand.TextChanged += (_, _) => label.Text = command.ToolBarText;
        return content;
    }

    private void SetIcon(Image image, Func<float, Eto.Drawing.Image?> getIcon) =>
        EtoPlatform.Current.AttachIconDependency(this, scale => image.Source = getIcon(scale)?.ToWpf());
}
