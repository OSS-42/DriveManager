using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DriveManager.Core;

namespace DriveManager;

/// <summary>The folder tree next to the sunburst, kept in sync through the model.</summary>
internal sealed class ExploreView : Grid
{
    private readonly ScanModel model;
    private readonly TreeList tree;
    private readonly SunburstView sunburst;

    public ExploreView(ScanModel model)
    {
        this.model = model;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(460), MinWidth = 300 });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });

        tree = new TreeList(model);
        Children.Add(tree);

        var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        splitter.SetResourceReference(BackgroundProperty, "DividerStrokeColorDefaultBrush");
        SetColumn(splitter, 1);
        Children.Add(splitter);

        sunburst = new SunburstView(model);
        SetColumn(sunburst, 2);
        Children.Add(sunburst);
    }

    public void ContentChanged()
    {
        tree.Refresh();
        sunburst.Refresh();
    }

    public void SelectionChanged()
    {
        tree.SyncSelection();
        sunburst.Refresh();
    }
}

/// <summary>
/// The folder tree: every open folder's items, largest first, each with its size and its share
/// of the folder it is in. Ctrl-click and Shift-click select several items; double-clicking a
/// folder puts it in the middle of the sunburst.
/// </summary>
internal sealed class TreeList : ListBox
{
    private readonly ScanModel model;
    private readonly Dictionary<FileNode, TreeRowItem> items = new(ReferenceEqualityComparer.Instance);
    private bool syncing;

    public TreeList(ScanModel model)
    {
        this.model = model;
        SelectionMode = SelectionMode.Extended;
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Standard);
        ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
        SelectionChanged += OnSelectionChanged;

        var menu = new ContextMenu();
        var show = new MenuItem { Header = "Show in File Explorer" };
        show.Click += (_, _) => ScanModel.ShowInExplorer(SelectedNodes());
        menu.Items.Add(show);
        var open = new MenuItem { Header = "Put in the middle of the chart" };
        open.Click += (_, _) => { if (SelectedNodes().FirstOrDefault() is { } node) model.ZoomInto(node); };
        menu.Items.Add(open);
        ContextMenu = menu;

        Refresh();
    }

    private List<FileNode> SelectedNodes() => SelectedItems.OfType<TreeRowItem>().Select(i => i.Node).ToList();

    /// <summary>Lists the rows again after folders opened or closed or items left the tree.</summary>
    public void Refresh()
    {
        syncing = true;
        var rows = model.Rows();
        var wanted = new List<TreeRowItem>(rows.Count);
        foreach (var row in rows)
        {
            if (!items.TryGetValue(row.Node, out var item))
            {
                item = new TreeRowItem(row.Node, model);
                item.MouseDoubleClick += OnDoubleClick;
                items[row.Node] = item;
            }
            item.Update(row.Depth);
            wanted.Add(item);
        }
        ItemsSource = null;
        Items.Clear();
        ItemsSource = wanted;
        syncing = false;
        SyncSelection();
    }

    /// <summary>Selects in the list what is selected in the model, and scrolls to the focus.</summary>
    public void SyncSelection()
    {
        syncing = true;
        SelectedItems.Clear();
        if (ItemsSource is List<TreeRowItem> list)
        {
            foreach (var item in list.Where(i => model.IsSelected(i.Node))) SelectedItems.Add(item);
        }
        syncing = false;
        if (model.Focus is { } focus && items.TryGetValue(focus, out var row) && ItemsSource is List<TreeRowItem> rows && rows.Contains(row))
        {
            ScrollIntoView(row);
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing) return;
        // Items selected in the sunburst may sit in folders the tree has closed: keep them.
        var visible = new HashSet<FileNode>((ItemsSource as List<TreeRowItem>)?.Select(i => i.Node) ?? Enumerable.Empty<FileNode>(),
            ReferenceEqualityComparer.Instance);
        var hidden = model.SelectedItems.Where(n => !visible.Contains(n));
        model.SetSelection(SelectedNodes().Concat(hidden).ToList());
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is TreeRowItem item)
        {
            model.ZoomInto(item.Node);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (SelectedItem is TreeRowItem item && item.Node.IsDirectory && item.Node.Children.Count > 0
            && ((e.Key == Key.Right && !model.IsExpanded(item.Node)) || (e.Key == Key.Left && model.IsExpanded(item.Node))))
        {
            model.Toggle(item.Node);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }
}

/// <summary>One line of the tree. Its controls are made the first time it scrolls into view.</summary>
internal sealed class TreeRowItem : ListBoxItem
{
    public FileNode Node { get; }
    private readonly ScanModel model;
    private int depth = -1;
    private bool built;

    public TreeRowItem(FileNode node, ScanModel model)
    {
        Node = node;
        this.model = model;
        Padding = new Thickness(4, 2, 8, 2);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Loaded += (_, _) => Build();
    }

    public void Update(int newDepth)
    {
        depth = newDepth;
        // Sizes and open state change after a move to the Recycle Bin or a click.
        built = false;
        if (IsLoaded) Build();
    }

    private void Build()
    {
        if (built) return;
        built = true;
        var line = new DockPanel { LastChildFill = true };

        var size = new TextBlock { Text = Format.Bytes(Node.Size), Width = 80, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        size.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        DockPanel.SetDock(size, Dock.Right);
        line.Children.Add(size);

        var share = Node.Parent is { Size: > 0 } parent ? (double)Node.Size / parent.Size : 1;
        var bar = Ui.ShareBar(share);
        bar.Margin = new Thickness(8, 0, 4, 0);
        DockPanel.SetDock(bar, Dock.Right);
        line.Children.Add(bar);

        var indent = new Border { Width = Math.Max(0, depth) * 16 };
        DockPanel.SetDock(indent, Dock.Left);
        line.Children.Add(indent);

        UIElement chevron;
        if (Node.IsDirectory && Node.Children.Count > 0)
        {
            var toggle = Ui.IconButton(model.IsExpanded(Node) ? Ui.Glyph.ChevronDown : Ui.Glyph.ChevronRight, () => model.Toggle(Node),
                model.IsExpanded(Node) ? "Close" : "Open", 10);
            toggle.Padding = new Thickness(3);
            toggle.Width = 20;
            chevron = toggle;
        }
        else
        {
            chevron = new Border { Width = 20 };
        }
        DockPanel.SetDock(chevron, Dock.Left);
        line.Children.Add(chevron);

        var icon = Ui.Icon(Node.IsDirectory ? Ui.Glyph.Folder : Ui.Glyph.Document, 14,
            Node.IsDirectory ? (TryFindResource("AccentTextFillColorPrimaryBrush") as Brush) : null);
        icon.Margin = new Thickness(2, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        line.Children.Add(icon);

        line.Children.Add(new TextBlock { Text = Node.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        Content = line;
        ToolTip = Node.Path;
    }
}
