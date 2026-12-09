using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DriveManager.Core;
using Microsoft.Win32;

namespace DriveManager;

/// <summary>The window: a toolbar, then the welcome screen, the scan's progress, or the
/// Overview and Explore screens with the Selected tray and the drive bar.</summary>
public sealed class MainWindow : Window
{
    public ScanModel Model { get; } = new();

    private enum Screen { Overview, Explore }
    private Screen screen = Screen.Overview;

    private readonly ContentControl body = new();
    private readonly ToggleButton overviewTab;
    private readonly ToggleButton exploreTab;
    private readonly Button refreshButton;
    private readonly Button revealButton;
    private readonly ComboBox drivePicker = new() { MinWidth = 150, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock progressText = Ui.Text("", 13, secondary: true);

    // Made for each scan and kept while it is shown, so their scroll position and open rows stay.
    private OverviewView? overview;
    private ExploreView? explore;
    private SelectedTray? tray;
    private Grid? doneLayout;

    public MainWindow()
    {
        Title = "DriveManager";
        Width = 1180;
        Height = 780;
        MinWidth = 900;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try
        {
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/AppIcon.ico"));
        }
        catch (Exception)
        {
            // The window still works with the default icon.
        }

        overviewTab = Tab("Overview", () => Show(Screen.Overview));
        exploreTab = Tab("Explore", () => Show(Screen.Explore));
        refreshButton = Ui.Button("Refresh", Model.Rescan, tip: "Scan the same drive or folder again (F5)");
        revealButton = Ui.Button("Show in Explorer", () => ScanModel.ShowInExplorer(Model.SelectedItems), tip: "Show the selected items in File Explorer");

        var toolbar = new DockPanel { Margin = new Thickness(12, 8, 12, 8), LastChildFill = false };
        var tabs = Ui.Row(0, overviewTab, exploreTab);
        DockPanel.SetDock(tabs, Dock.Left);
        toolbar.Children.Add(tabs);
        var actions = Ui.Row(8,
            refreshButton,
            drivePicker,
            Ui.Button("Scan Drive", ScanChosenDrive, tip: "Scan the whole drive chosen on the left"),
            Ui.Button("Scan Folder…", ChooseFolder),
            revealButton,
            Ui.IconButton(Ui.Glyph.Settings, OpenSettings, "Settings (Ctrl+,)", 16));
        DockPanel.SetDock(actions, Dock.Right);
        toolbar.Children.Add(actions);

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        var line = Ui.Divider();
        DockPanel.SetDock(line, Dock.Top);
        root.Children.Add(line);
        root.Children.Add(body);
        Content = root;

        FillDrives();
        Model.ContentChanged += OnContentChanged;
        Model.SelectionChanged += OnSelectionChanged;
        Model.ScanProgress += count => progressText.Text = $"{Format.Number(count)} files so far";

        AddShortcut(Key.F5, ModifierKeys.None, Model.Rescan);
        AddShortcut(Key.R, ModifierKeys.Control, Model.Rescan);
        AddShortcut(Key.Z, ModifierKeys.Control, () => { if (Model.LastTrash?.Items.Count > 0) Model.UndoLastTrash(); });
        AddShortcut(Key.OemComma, ModifierKeys.Control, OpenSettings);
        AddShortcut(Key.Delete, ModifierKeys.None, () => tray?.ConfirmMove());
        AddShortcut(Key.D1, ModifierKeys.Control, () => Show(Screen.Overview));
        AddShortcut(Key.D2, ModifierKeys.Control, () => Show(Screen.Explore));

        Render();
    }

    private void AddShortcut(Key key, ModifierKeys modifiers, Action action)
    {
        var command = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(command, (_, _) => { if (!Model.IsScanning) action(); }));
        InputBindings.Add(new KeyBinding(command, key, modifiers));
    }

    private static ToggleButton Tab(string title, Action click)
    {
        var tab = new ToggleButton { Content = title, Padding = new Thickness(16, 5, 16, 6), MinWidth = 96 };
        tab.Click += (_, _) => click();
        return tab;
    }

    private void FillDrives()
    {
        var system = Model.Context.SystemDrive + @"\";
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
        {
            var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel;
            drivePicker.Items.Add(new ComboBoxItem { Content = $"{label} ({drive.Name.TrimEnd('\\')})", Tag = drive.Name });
        }
        if (drivePicker.Items.Count == 0) drivePicker.Items.Add(new ComboBoxItem { Content = $"Local Disk ({system.TrimEnd('\\')})", Tag = system });
        drivePicker.SelectedItem = drivePicker.Items.OfType<ComboBoxItem>().FirstOrDefault(i => PathText.Same((string)i.Tag, system))
            ?? drivePicker.Items[0];
    }

    private string ChosenDrive => (drivePicker.SelectedItem as ComboBoxItem)?.Tag as string ?? Model.Context.SystemDrive + @"\";

    private void ScanChosenDrive()
    {
        Show(Screen.Overview, render: false);
        Model.Scan(ChosenDrive);
    }

    private void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog(this) == true) Model.Scan(dialog.FolderName);
    }

    private void OpenSettings()
    {
        new SettingsWindow(Model.Settings) { Owner = this }.ShowDialog();
    }

    private void Show(Screen next, bool render = true)
    {
        screen = next;
        if (render) Render();
    }

    private void OnContentChanged()
    {
        if (Model.State != ScanModel.Phase.Done)
        {
            overview = null;
            explore = null;
            tray = null;
        }
        Render();
    }

    private void OnSelectionChanged()
    {
        if (Model.State != ScanModel.Phase.Done) return;
        overview?.SelectionChanged();
        explore?.SelectionChanged();
        RenderChrome();
    }

    private void Render()
    {
        overviewTab.IsChecked = screen == Screen.Overview;
        exploreTab.IsChecked = screen == Screen.Explore;
        var done = Model.State == ScanModel.Phase.Done && Model.Result != null;
        overviewTab.IsEnabled = exploreTab.IsEnabled = revealButton.IsEnabled = done;
        refreshButton.IsEnabled = Model.LastScanPath != null && !Model.IsScanning;
        IsEnabledToolbar(!Model.IsScanning);

        switch (Model.State)
        {
            case ScanModel.Phase.Idle:
                body.Content = Welcome();
                break;
            case ScanModel.Phase.Scanning:
                progressText.Text = "";
                var scanning = Ui.Column(12,
                    Ui.Text($"Scanning {Model.ScanningPath}…", 16),
                    new ProgressBar { IsIndeterminate = true, Width = 280 },
                    progressText);
                foreach (FrameworkElement child in scanning.Children) child.HorizontalAlignment = HorizontalAlignment.Center;
                scanning.VerticalAlignment = VerticalAlignment.Center;
                body.Content = scanning;
                break;
            case ScanModel.Phase.Done:
                RenderDone();
                break;
        }
    }

    private void IsEnabledToolbar(bool enabled)
    {
        drivePicker.IsEnabled = enabled;
    }

    private void RenderDone()
    {
        if (Model.Result is not { } result) return;
        overview ??= new OverviewView(Model);
        explore ??= new ExploreView(Model);
        tray ??= new SelectedTray(Model);
        if (screen == Screen.Overview) overview.Rebuild(); else explore.ContentChanged();

        doneLayout = new Grid();
        doneLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // path bar
        doneLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // banner
        doneLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        doneLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // drive bar

        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Detach(overview);
        Detach(explore);
        Detach(tray);
        main.Children.Add(screen == Screen.Overview ? overview : explore);
        Grid.SetColumn(tray, 1);
        main.Children.Add(tray);
        Grid.SetRow(main, 2);
        doneLayout.Children.Add(main);

        var bottom = new DockPanel();
        var line = Ui.Divider();
        DockPanel.SetDock(line, Dock.Top);
        bottom.Children.Add(line);
        bottom.Children.Add(new DiskBar(Model, result));
        Grid.SetRow(bottom, 3);
        doneLayout.Children.Add(bottom);

        body.Content = doneLayout;
        RenderChrome();
    }

    /// <summary>Redraws the parts that follow the selection: the path bar, the trash banner and the tray.</summary>
    private void RenderChrome()
    {
        if (doneLayout == null || tray == null) return;
        foreach (var old in doneLayout.Children.OfType<FrameworkElement>().Where(c => c.Tag as string == "chrome").ToList())
        {
            doneLayout.Children.Remove(old);
        }
        var top = new StackPanel { Tag = "chrome" };
        top.Children.Add(new PathBar(Model));
        top.Children.Add(Ui.Divider());
        Grid.SetRow(top, 0);
        doneLayout.Children.Add(top);
        if (Model.LastTrash is { } batch)
        {
            var banner = new StackPanel { Tag = "chrome" };
            banner.Children.Add(new TrashBanner(Model, batch));
            banner.Children.Add(Ui.Divider());
            Grid.SetRow(banner, 1);
            doneLayout.Children.Add(banner);
        }
        tray.Visibility = Model.HasSelection ? Visibility.Visible : Visibility.Collapsed;
        if (Model.HasSelection) tray.Refresh();
        revealButton.IsEnabled = Model.HasSelection;
    }

    private static void Detach(FrameworkElement element)
    {
        if (element.Parent is Panel panel) panel.Children.Remove(element);
    }

    private UIElement Welcome()
    {
        var icon = Ui.Icon(Ui.Glyph.Drive, 56);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var title = Ui.Text("See what takes space on your drive", 22);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var system = Model.Context.SystemDrive;
        var scan = Ui.Button($"Scan {system} drive", () =>
        {
            Show(Screen.Overview, render: false);
            Model.Scan(system + @"\");
        }, accent: true);
        scan.IsDefault = true;
        scan.FontSize = 15;
        var folder = Ui.Button("Scan a Folder…", ChooseFolder);
        folder.FontSize = 15;
        var buttons = Ui.Row(12, scan, folder);
        buttons.HorizontalAlignment = HorizontalAlignment.Center;
        var hint = Ui.Text(Elevation.IsAdministrator
            ? "Running as administrator: every folder can be read."
            : "Some system folders can only be read as administrator. You can restart as administrator after the scan.", 12, secondary: true);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        var welcome = Ui.Column(16, icon, title, buttons, hint);
        welcome.VerticalAlignment = VerticalAlignment.Center;
        return welcome;
    }
}
