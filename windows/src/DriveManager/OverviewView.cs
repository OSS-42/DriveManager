using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DriveManager.Core;

namespace DriveManager;

/// <summary>The first screen after a scan: the health score, then the junk found, grouped by
/// how safe it is to remove, then the Windows files check.</summary>
internal sealed class OverviewView : ScrollViewer
{
    private readonly ScanModel model;
    private readonly StackPanel content = new() { MaxWidth = 780, Margin = new Thickness(24, 20, 24, 24) };
    /// <summary>Select buttons to relabel when the selection changes, without rebuilding.</summary>
    private readonly List<(Button Button, Suggestion Suggestion)> selectButtons = new();
    /// <summary>Suggestions whose item lists are open, kept across rebuilds.</summary>
    private readonly HashSet<string> openSuggestions = new();
    private readonly HashSet<string> copiedCommands = new();

    public OverviewView(ScanModel model)
    {
        this.model = model;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Content = content;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        Rebuild();
    }

    public void Rebuild()
    {
        content.Children.Clear();
        selectButtons.Clear();
        if (model.Health is { } health) Add(HealthHeader(health), 0);
        if (model.Suggestions.Count == 0)
        {
            Add(Ui.Text("No junk found by the cleanup rules.", secondary: true), 24);
        }
        foreach (var level in Enum.GetValues<SafetyLevel>())
        {
            var group = model.Suggestions.Where(s => s.Rule.Level == level).ToList();
            if (group.Count > 0) Add(Section(level, group), 24);
        }
        Add(Ui.Divider(), 24);
        Add(WindowsFilesSection(), 16);
    }

    /// <summary>Relabels the Select buttons after the selection changed.</summary>
    public void SelectionChanged()
    {
        foreach (var (button, suggestion) in selectButtons) LabelSelectButton(button, suggestion);
    }

    private void Add(UIElement element, double top)
    {
        if (element is FrameworkElement framework) framework.Margin = new Thickness(0, top, 0, 0);
        content.Children.Add(element);
    }

    private long SafeSize => model.SafeItems.Sum(i => i.Size);

    private UIElement HealthHeader(HealthScore health)
    {
        var color = health.Value switch
        {
            >= 80 => Ui.LevelColor(SafetyLevel.Safe),
            >= 50 => Ui.LevelColor(SafetyLevel.Review),
            _ => Ui.LevelColor(SafetyLevel.Careful),
        };
        var ring = new Grid { Width = 120, Height = 120, VerticalAlignment = VerticalAlignment.Top };
        var track = new Ellipse { StrokeThickness = 10 };
        track.SetResourceReference(Shape.StrokeProperty, "ControlStrongFillColorDisabledBrush");
        ring.Children.Add(track);
        ring.Children.Add(new Path
        {
            Data = Arc(60, 60, 55, health.Value / 100.0),
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 10,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        });
        var number = Ui.Column(0,
            new TextBlock { Text = health.Value.ToString(), FontSize = 40, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
            Ui.Text("of 100", 12, secondary: true));
        ((TextBlock)number.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        ring.Children.Add(number);

        var parts = new StackPanel();
        parts.Children.Add(Ui.Text(health.Note, 18, wrap: true));
        foreach (var part in health.Parts)
        {
            var line = Ui.Row(12,
                new TextBlock { Text = part.Name, Width = 170, VerticalAlignment = VerticalAlignment.Center },
                new ProgressBar { Value = part.Ratio * 100, Width = 140, Height = 6, VerticalAlignment = VerticalAlignment.Center },
                Ui.Text($"{Math.Round(part.Points, MidpointRounding.AwayFromZero)} / {part.MaxPoints:0}", secondary: true));
            line.Margin = new Thickness(0, 8, 0, 0);
            line.ToolTip = part.Help;
            line.Background = Brushes.Transparent;
            parts.Children.Add(line);
        }
        var header = Ui.Row(24, ring, parts);
        parts.VerticalAlignment = VerticalAlignment.Center;
        return header;
    }

    /// <summary>A circle arc from 12 o'clock, clockwise, covering <paramref name="fraction"/> of a turn.</summary>
    private static Geometry Arc(double cx, double cy, double radius, double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 0.9999);
        if (fraction <= 0) return Geometry.Empty;
        var angle = fraction * 2 * Math.PI;
        var start = new Point(cx, cy - radius);
        var end = new Point(cx + radius * Math.Sin(angle), cy - radius * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        return new PathGeometry(new[] { figure });
    }

    private UIElement Section(SafetyLevel level, List<Suggestion> group)
    {
        var heading = new DockPanel { LastChildFill = true };
        if (level == SafetyLevel.Safe)
        {
            var clean = Ui.Button($"Clean all Safe items ({Format.Bytes(SafeSize)})", ConfirmCleanAllSafe, accent: true,
                tip: "Move every Safe item to the Recycle Bin, after you confirm. You can undo it.");
            DockPanel.SetDock(clean, Dock.Right);
            heading.Children.Add(clean);
        }
        heading.Children.Add(Ui.Row(10, Ui.LevelBadge(level), Ui.Text(level.Explanation(), secondary: true)));

        var rows = new StackPanel();
        for (var i = 0; i < group.Count; i++)
        {
            if (i > 0) rows.Children.Add(Ui.Divider());
            rows.Children.Add(SuggestionRow(group[i], showsLevel: false));
        }
        return Ui.Column(8, heading, Ui.Card(rows));
    }

    private void ConfirmCleanAllSafe()
    {
        var owner = Window.GetWindow(this);
        if (Ui.Confirm(owner, $"Move all Safe items ({Format.Bytes(SafeSize)}) to the Recycle Bin?",
                "These are caches, temporary files and crash reports that are rebuilt when needed. Close your browsers and apps first; files still in use are skipped. You can undo this, and the space is freed when you empty the Recycle Bin."))
        {
            model.CleanAllSafe();
        }
    }

    private UIElement SuggestionRow(Suggestion suggestion, bool showsLevel)
    {
        var header = new DockPanel { Margin = new Thickness(0, 8, 0, 8), LastChildFill = true };

        var select = new Button { Width = 104, Padding = new Thickness(8, 4, 8, 5), VerticalAlignment = VerticalAlignment.Center };
        select.Click += (_, _) => model.ToggleSelection(suggestion);
        LabelSelectButton(select, suggestion);
        selectButtons.Add((select, suggestion));
        DockPanel.SetDock(select, Dock.Right);
        header.Children.Add(select);

        var size = new TextBlock { Text = Format.Bytes(suggestion.Size), Width = 90, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(size, Dock.Right);
        header.Children.Add(size);

        if (!showsLevel)
        {
            var points = new TextBlock
            {
                Text = $"+{model.Points(suggestion)} pts",
                Foreground = new SolidColorBrush(Ui.LevelColor(SafetyLevel.Safe)),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Points the health score gains once these items are gone and the Recycle Bin is emptied",
            };
            DockPanel.SetDock(points, Dock.Right);
            header.Children.Add(points);
        }

        if (suggestion.Rule.Explain is { } explain)
        {
            var help = Ui.ExplainButton(suggestion.Rule.Title, explain);
            help.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(help, Dock.Left);
            header.Children.Add(help);
        }
        var title = Ui.Row(8, Ui.Text(suggestion.Rule.Title, 14, FontWeights.SemiBold));
        if (showsLevel) title.Children.Add(Ui.LevelBadge(suggestion.Rule.Level));
        header.Children.Add(Ui.Column(2, title, Ui.Text(suggestion.Rule.Detail, 13, secondary: true, wrap: true)));

        var expander = new Expander
        {
            Header = header,
            IsExpanded = openSuggestions.Contains(suggestion.Id),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
        };
        expander.Expanded += (_, _) =>
        {
            openSuggestions.Add(suggestion.Id);
            expander.Content ??= ItemList(suggestion);
        };
        expander.Collapsed += (_, _) => openSuggestions.Remove(suggestion.Id);
        if (expander.IsExpanded) expander.Content = ItemList(suggestion);
        return expander;
    }

    private void LabelSelectButton(Button button, Suggestion suggestion)
    {
        var all = suggestion.Items.All(model.IsSelected);
        button.Content = Ui.Row(6, Ui.Icon(all ? Ui.Glyph.Check : Ui.Glyph.Add, 12), new TextBlock { Text = all ? "Selected" : "Select" });
        button.ToolTip = all
            ? "Take these items out of the Selected list"
            : "Add these items to the Selected list on the right, then move them to the Recycle Bin from there";
        if (all) button.SetResourceReference(StyleProperty, "AccentButtonStyle");
        else button.ClearValue(StyleProperty);
    }

    private static UIElement ItemList(Suggestion suggestion)
    {
        var list = new StackPanel { Margin = new Thickness(36, 0, 0, 10) };
        foreach (var item in suggestion.Items.Take(200))
        {
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var reveal = Ui.IconButton(Ui.Glyph.Search, () => ScanModel.ShowInExplorer(new[] { item }), "Show in File Explorer", 12);
            DockPanel.SetDock(reveal, Dock.Right);
            line.Children.Add(reveal);
            var size = Ui.Text(Format.Bytes(item.Size), 13, secondary: true);
            size.Margin = new Thickness(12, 0, 4, 0);
            DockPanel.SetDock(size, Dock.Right);
            line.Children.Add(size);
            var icon = Ui.Icon(item.IsDirectory ? Ui.Glyph.Folder : Ui.Glyph.Document, 12);
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            line.Children.Add(icon);
            var path = Ui.Text(item.Path, 13);
            path.ToolTip = item.Path;
            line.Children.Add(path);
            list.Children.Add(line);
        }
        if (suggestion.Items.Count > 200)
        {
            list.Children.Add(Ui.Text($"and {Format.Number(suggestion.Items.Count - 200)} more", 13, secondary: true));
        }
        return list;
    }

    /// <summary>Windows files worth removing, found only when the user asks.</summary>
    private UIElement WindowsFilesSection()
    {
        var heading = new DockPanel();
        UIElement action = model.IsCheckingSystem
            ? new ProgressBar { IsIndeterminate = true, Width = 100, Height = 4, VerticalAlignment = VerticalAlignment.Center }
            : Ui.Button(model.SystemSuggestions == null ? "Check Windows files" : "Check again", model.CheckSystemFiles);
        DockPanel.SetDock(action, Dock.Right);
        heading.Children.Add(action);
        heading.Children.Add(Ui.Column(2,
            Ui.Text("Windows files", 18, FontWeights.SemiBold),
            Ui.Text("Windows temporary files, update downloads, logs, crash dumps, restore points and upgrade leftovers. Most need administrator rights to remove.", 13, secondary: true, wrap: true)));
        ((FrameworkElement)heading.Children[1]).Margin = new Thickness(0, 0, 16, 0);

        var section = Ui.Column(8, heading);
        if (model.SystemSuggestions is not { } found) return section;

        if (!model.ScannedSystemDrive)
        {
            section.Children.Add(Ui.Text($"Scan the {model.Context.SystemDrive} drive to check Windows' own folders. Only restore points are checked for this scan.", 13, secondary: true, wrap: true));
        }
        if (found.Count > 0 && !Elevation.IsAdministrator)
        {
            var restart = Ui.Row(12,
                Ui.Text("Most of these can only be moved by an administrator.", 13, secondary: true),
                Ui.Button("Restart as administrator", () => Elevation.RestartAsAdministrator(model.LastScanPath)));
            section.Children.Add(restart);
        }
        var rows = new StackPanel();
        void AddRow(UIElement row)
        {
            if (rows.Children.Count > 0) rows.Children.Add(Ui.Divider());
            rows.Children.Add(row);
        }
        foreach (var suggestion in found) AddRow(SuggestionRow(suggestion, showsLevel: true));
        foreach (var item in model.CommandItems) AddRow(CommandRow(item));
        if (rows.Children.Count == 0)
        {
            if (!model.IsCheckingSystem) section.Children.Add(Ui.Text("Nothing worth removing found.", secondary: true));
        }
        else
        {
            section.Children.Add(Ui.Card(rows));
        }
        return section;
    }

    /// <summary>A Windows item removed with a Windows tool rather than the Recycle Bin. The button
    /// copies the command to paste in Terminal (Admin).</summary>
    private UIElement CommandRow(CommandItem item)
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        if (item.Command is { } command)
        {
            var copied = copiedCommands.Contains(item.Id);
            var copy = new Button { Padding = new Thickness(8, 4, 8, 5), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Copy the command, then paste it in Terminal (Admin)" };
            void Label(bool done) => copy.Content = Ui.Row(6, Ui.Icon(done ? Ui.Glyph.Check : Ui.Glyph.Copy, 12), new TextBlock { Text = done ? "Copied" : "Copy command" });
            Label(copied);
            copy.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(command);
                    copiedCommands.Add(item.Id);
                    Label(true);
                }
                catch (Exception)
                {
                    // The clipboard is busy; the command can still be selected and copied by hand.
                }
            };
            DockPanel.SetDock(copy, Dock.Right);
            row.Children.Add(copy);
        }
        if (item.Size is { } size)
        {
            var sizeText = new TextBlock { Text = Format.Bytes(size), Width = 90, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(sizeText, Dock.Right);
            row.Children.Add(sizeText);
        }
        var help = Ui.ExplainButton(item.Title, item.Explain);
        help.Margin = new Thickness(0, 0, 8, 0);
        help.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(help, Dock.Left);
        row.Children.Add(help);

        var text = Ui.Column(2, Ui.Text(item.Title, 14, FontWeights.SemiBold), Ui.Text(item.Detail, 13, secondary: true, wrap: true));
        if (item.Command != null)
        {
            var commandText = new TextBox
            {
                Text = item.Command,
                IsReadOnly = true,
                FontFamily = Ui.Mono,
                FontSize = 12,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                MinHeight = 0,
            };
            commandText.SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
            text.Children.Add(commandText);
        }
        row.Children.Add(text);
        return row;
    }
}
