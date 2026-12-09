using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DriveManager.Core;

namespace DriveManager;

/// <summary>The items picked for removal, their total, and the button that moves them to the
/// Recycle Bin. Protected items show a lock and the reason.</summary>
internal sealed class SelectedTray : Border
{
    private readonly ScanModel model;

    public SelectedTray(ScanModel model)
    {
        this.model = model;
        Width = 330;
        Padding = new Thickness(12);
        BorderThickness = new Thickness(1, 0, 0, 0);
        SetResourceReference(BorderBrushProperty, "DividerStrokeColorDefaultBrush");
    }

    private IReadOnlyList<FileNode> Movable(IReadOnlyList<FileNode> items) =>
        items.Where(i => Protection.Reason(i.Path, model.Context) == null).ToList();

    public void Refresh()
    {
        var items = model.SelectedItems;
        var movable = Movable(items);
        var size = movable.Sum(i => i.Size);

        var layout = new DockPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var count = Ui.Text(Ui.Plural(items.Count, "item", "items"), secondary: true);
        DockPanel.SetDock(count, Dock.Right);
        header.Children.Add(count);
        header.Children.Add(Ui.Text("Selected", 15, FontWeights.SemiBold));
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var move = new Button
        {
            Content = Ui.Row(8, Ui.Icon(Ui.Glyph.Delete, 14, Brushes.White), new TextBlock { Text = $"Move {Format.Bytes(size)} to Recycle Bin", Foreground = Brushes.White }),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(12, 8, 12, 9),
            Margin = new Thickness(0, 8, 0, 0),
            IsEnabled = movable.Count > 0,
            ToolTip = "Delete key",
        };
        move.SetResourceReference(StyleProperty, "AccentButtonStyle");
        move.Background = new SolidColorBrush(Ui.LevelColor(SafetyLevel.Careful));
        move.Click += (_, _) => ConfirmMove();
        DockPanel.SetDock(move, Dock.Bottom);
        layout.Children.Add(move);

        var list = new StackPanel();
        foreach (var node in items.Take(500)) list.Children.Add(ItemRow(node));
        if (items.Count > 500) list.Children.Add(Ui.Text($"and {Format.Number(items.Count - 500)} more", 12, secondary: true));
        layout.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Child = layout;
    }

    /// <summary>Asks, then moves the selected items to the Recycle Bin.</summary>
    public void ConfirmMove()
    {
        var movable = Movable(model.SelectedItems);
        if (movable.Count == 0) return;
        var size = movable.Sum(i => i.Size);
        if (Ui.Confirm(Window.GetWindow(this), $"Move {Ui.Plural(movable.Count, "item", "items")} ({Format.Bytes(size)}) to the Recycle Bin?",
                "You can undo this here, or restore items from the Recycle Bin. The space is freed when you empty the Recycle Bin."))
        {
            model.MoveSelectionToRecycleBin();
        }
    }

    private UIElement ItemRow(FileNode node)
    {
        var reason = Protection.Reason(node.Path, model.Context);
        var warning = new SolidColorBrush(Ui.LevelColor(SafetyLevel.Review));
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };

        var remove = Ui.IconButton(Ui.Glyph.Close, () => model.Deselect(node), "Remove from the selection", 10);
        DockPanel.SetDock(remove, Dock.Right);
        row.Children.Add(remove);
        var size = Ui.Text(Format.Bytes(node.Size), 13, secondary: true);
        size.Margin = new Thickness(6, 0, 2, 0);
        DockPanel.SetDock(size, Dock.Right);
        row.Children.Add(size);

        var icon = Ui.Icon(reason != null ? Ui.Glyph.Lock : node.IsDirectory ? Ui.Glyph.Folder : Ui.Glyph.Document, 14, reason != null ? warning : null);
        icon.Width = 18;
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);

        var detail = Ui.Text(reason ?? node.Path, 12, secondary: reason == null);
        if (reason != null) detail.Foreground = warning;
        detail.ToolTip = reason ?? node.Path;
        row.Children.Add(Ui.Column(1, Ui.Text(node.Name, 13), detail));
        return row;
    }
}

/// <summary>Shown after a move to the Recycle Bin: what moved, what was skipped, and Undo.</summary>
internal sealed class TrashBanner : Border
{
    public TrashBanner(ScanModel model, ScanModel.TrashBatch batch)
    {
        Background = new SolidColorBrush(Color.FromArgb(0x30, 0xF2, 0xC2, 0x00));
        Padding = new Thickness(12, 8, 12, 8);
        var layout = new DockPanel();

        var close = Ui.IconButton(Ui.Glyph.Close, model.DismissLastTrash, "Dismiss", 10);
        DockPanel.SetDock(close, Dock.Right);
        layout.Children.Add(close);
        if (batch.Items.Count > 0)
        {
            var undo = Ui.Button("Undo", model.UndoLastTrash, tip: "Put these items back (Ctrl+Z)");
            undo.Margin = new Thickness(12, 0, 8, 0);
            DockPanel.SetDock(undo, Dock.Right);
            layout.Children.Add(undo);
        }
        var icon = Ui.Icon(Ui.Glyph.Delete, 16);
        icon.Margin = new Thickness(0, 0, 12, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        layout.Children.Add(icon);

        var lines = new StackPanel();
        if (batch.Items.Count > 0)
        {
            lines.Children.Add(Ui.Text($"Moved {Ui.Plural(batch.Items.Count, "item", "items")} ({Format.Bytes(batch.Size)}) to the Recycle Bin. Empty the Recycle Bin to free the space.", wrap: true));
        }
        foreach (var item in batch.Skipped.Take(3))
        {
            lines.Children.Add(Ui.Text($"Skipped {PathText.LastComponent(item.Path)}: {item.Reason}", 12, secondary: true, wrap: true));
        }
        if (batch.Skipped.Count > 3)
        {
            lines.Children.Add(Ui.Text($"and {Format.Number(batch.Skipped.Count - 3)} more skipped", 12, secondary: true));
        }
        if (batch.Skipped.Any(s => s.Reason.StartsWith("Needs administrator")) && !Elevation.IsAdministrator)
        {
            var restart = Ui.Button("Restart as administrator", () => Elevation.RestartAsAdministrator(model.LastScanPath));
            restart.HorizontalAlignment = HorizontalAlignment.Left;
            restart.Margin = new Thickness(0, 6, 0, 0);
            lines.Children.Add(restart);
        }
        layout.Children.Add(lines);
        Child = layout;
    }
}

/// <summary>How the drive's space divides into scanned files, hidden space and free space.
/// Hidden space is used space the scan found in no file: restore points, the file system's
/// own records and folders that could not be read.</summary>
internal sealed class DiskBar : StackPanel
{
    public DiskBar(ScanModel model, ScanResult result)
    {
        Margin = new Thickness(12);
        var files = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? SystemColors.HighlightBrush;
        var hiddenColor = new SolidColorBrush(Color.FromRgb(0x88, 0x5E, 0xD8));
        var freeColor = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));

        if (result.Volume is { } volume && result.HiddenSize is { } hidden)
        {
            var bar = new Grid { Height = 10, ClipToBounds = true };
            bar.Clip = null;
            var total = (double)Math.Max(1, volume.TotalCapacity);
            foreach (var share in new[] { result.TotalSize / total, hidden / total, volume.TotalFree / total })
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, share), GridUnitType.Star) });
            }
            var brushes = new[] { files, hiddenColor, freeColor };
            for (var i = 0; i < 3; i++)
            {
                var part = new Border { Background = brushes[i], Margin = new Thickness(0, 0, i < 2 ? 1 : 0, 0) };
                Grid.SetColumn(part, i);
                bar.Children.Add(part);
            }
            Children.Add(new Border { CornerRadius = new CornerRadius(5), Child = bar, ClipToBounds = true });

            var legend = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var name = Ui.Text($"{volume.Name}: {Format.Bytes(volume.TotalCapacity)}", 13, secondary: true);
            DockPanel.SetDock(name, Dock.Right);
            legend.Children.Add(name);
            legend.Children.Add(Ui.Row(16,
                Legend(files, "Files", result.TotalSize),
                Legend(hiddenColor, "Hidden space", hidden),
                Legend(freeColor, "Free", volume.TotalFree)));
            ((FrameworkElement)legend.Children[1]).ToolTip = "Hidden space is used space the scan found in no file: restore points, the file system's own records and folders that could not be read.";
            Children.Add(legend);
        }
        else
        {
            Children.Add(Ui.Text($"{Format.Bytes(result.TotalSize)} in {Ui.Plural(result.FileCount, "file", "files")}", 13));
        }

        var footer = Ui.Row(6, Ui.Text($"Scanned in {result.Duration.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture)} s", 12, secondary: true));
        if (result.UnreadablePaths.Count > 0)
        {
            footer.Children.Add(Ui.Text($"· {Ui.Plural(result.UnreadablePaths.Count, "folder", "folders")} could not be read" +
                (Elevation.IsAdministrator ? "." : ", so totals are low."), 12, secondary: true));
            if (!Elevation.IsAdministrator)
            {
                var restart = new Button { Content = "Restart as administrator to read them", Padding = new Thickness(8, 1, 8, 2), FontSize = 12, Margin = new Thickness(8, 0, 0, 0) };
                restart.Click += (_, _) => Elevation.RestartAsAdministrator(model.LastScanPath);
                footer.Children.Add(restart);
            }
        }
        footer.Margin = new Thickness(0, 4, 0, 0);
        Children.Add(footer);
    }

    private static StackPanel Legend(Brush color, string title, long size) =>
        Ui.Row(5, new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = color, VerticalAlignment = VerticalAlignment.Center },
            Ui.Text($"{title} {Format.Bytes(size)}", 13));
}

/// <summary>The path of the item clicked last, one button per folder, and a summary of the selection.</summary>
internal sealed class PathBar : DockPanel
{
    public PathBar(ScanModel model)
    {
        Margin = new Thickness(8, 4, 12, 4);
        var items = model.SelectedItems;
        if (items.Count > 1)
        {
            var clear = new Button { Content = "Clear", Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(8, 0, 0, 0) };
            clear.Click += (_, _) => model.ClearSelection();
            var summary = Ui.Row(0, Ui.Text($"{Ui.Plural(items.Count, "item", "items")} selected, {Format.Bytes(items.Sum(i => i.Size))}", 13, secondary: true), clear);
            DockPanel.SetDock(summary, Dock.Right);
            Children.Add(summary);
        }

        var chain = new List<FileNode>();
        for (var node = model.Focus ?? model.Center; node != null; node = node.Parent) chain.Add(node);
        chain.Reverse();
        var crumbs = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < chain.Count; i++)
        {
            var node = chain[i];
            if (i > 0) crumbs.Children.Add(Ui.Icon(Ui.Glyph.ChevronRight, 9));
            var crumb = new Button
            {
                Content = node.Name.TrimEnd('\\'),
                Padding = new Thickness(6, 2, 6, 3),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontWeight = node == model.Focus ? FontWeights.SemiBold : FontWeights.Normal,
            };
            crumb.Click += (_, _) =>
            {
                model.Select(node);
                model.ZoomInto(node);
            };
            crumbs.Children.Add(crumb);
        }
        var scroller = new ScrollViewer
        {
            Content = crumbs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        scroller.Loaded += (_, _) => scroller.ScrollToRightEnd();
        Children.Add(scroller);
    }
}
