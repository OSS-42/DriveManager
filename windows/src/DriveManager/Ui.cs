using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DriveManager.Core;

namespace DriveManager;

/// <summary>Small builders for the controls every screen uses, so the screens read as layout.
/// Colors come from the Windows 11 theme, so light and dark mode both work.</summary>
internal static class Ui
{
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    public static TextBlock Text(string text, double size = 14, FontWeight? weight = null, bool secondary = false, bool wrap = false)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (secondary) block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return block;
    }

    public static Button Button(string text, Action click, bool accent = false, string? tip = null)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 5, 12, 6), VerticalAlignment = VerticalAlignment.Center };
        if (accent) button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        if (tip != null) button.ToolTip = tip;
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A button that shows only a symbol from the Segoe Fluent Icons font.</summary>
    public static Button IconButton(string glyph, Action click, string tip, double size = 14)
    {
        var button = new Button
        {
            Content = Icon(glyph, size),
            ToolTip = tip,
            Padding = new Thickness(6),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => click();
        return button;
    }

    public static TextBlock Icon(string glyph, double size = 14, Brush? color = null)
    {
        var block = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (color != null) block.Foreground = color; else block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return block;
    }

    /// <summary>Glyphs of Segoe Fluent Icons.</summary>
    public static class Glyph
    {
        public const string Folder = "";
        public const string Document = "";
        public const string Drive = "";
        public const string Refresh = "";
        public const string Search = "";
        public const string Settings = "";
        public const string Delete = "";
        public const string Close = "";
        public const string Help = "";
        public const string ChevronRight = "";
        public const string ChevronDown = "";
        public const string Lock = "";
        public const string Copy = "";
        public const string Check = "";
        public const string Add = "";
        public const string Shield = "";
    }

    /// <summary>A rounded panel on the card background.</summary>
    public static Border Card(UIElement child, Thickness? padding = null)
    {
        var border = new Border
        {
            Child = child,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = padding ?? new Thickness(12, 0, 12, 0),
        };
        border.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return border;
    }

    public static Border Divider(bool vertical = false)
    {
        var line = new Border { Height = vertical ? double.NaN : 1, Width = vertical ? 1 : double.NaN };
        line.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        return line;
    }

    public static StackPanel Row(double spacing, params UIElement[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is FrameworkElement element && i > 0) element.Margin = new Thickness(spacing, element.Margin.Top, element.Margin.Right, element.Margin.Bottom);
            panel.Children.Add(children[i]);
        }
        return panel;
    }

    public static StackPanel Column(double spacing, params UIElement[] children)
    {
        var panel = new StackPanel();
        for (var i = 0; i < children.Length; i++)
        {
            if (children[i] is FrameworkElement element && i > 0) element.Margin = new Thickness(element.Margin.Left, spacing, element.Margin.Right, element.Margin.Bottom);
            panel.Children.Add(children[i]);
        }
        return panel;
    }

    public static Color LevelColor(SafetyLevel level) => level switch
    {
        SafetyLevel.Safe => Color.FromRgb(0x10, 0x9B, 0x48),
        SafetyLevel.Review => Color.FromRgb(0xE0, 0x7A, 0x00),
        _ => Color.FromRgb(0xD1, 0x34, 0x38),
    };

    public static string Title(this SafetyLevel level) => level switch
    {
        SafetyLevel.Safe => "Safe",
        SafetyLevel.Review => "Review",
        _ => "Careful",
    };

    public static string Explanation(this SafetyLevel level) => level switch
    {
        SafetyLevel.Safe => "Rebuilt or downloaded again when needed.",
        SafetyLevel.Review => "Usually not needed, but have a look first.",
        _ => "May matter to you. Check each item.",
    };

    public static Border LevelBadge(SafetyLevel level)
    {
        var color = LevelColor(level);
        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 1, 8, 2),
            Background = new SolidColorBrush(Color.FromArgb(0x33, color.R, color.G, color.B)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = level.Title(), FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(color) },
        };
    }

    /// <summary>A "?" button that shows what an item is, why it is there and how to clear it.</summary>
    public static Button ExplainButton(string title, Explanation explain)
    {
        var button = IconButton(Glyph.Help, () => { }, "What is this?", 16);
        var popup = new Popup
        {
            PlacementTarget = button,
            Placement = PlacementMode.Right,
            StaysOpen = false,
            AllowsTransparency = true,
        };
        var content = Column(12,
            Text(title, 15, FontWeights.SemiBold),
            Part("What is it?", explain.What),
            Part("Why is it here?", explain.Why),
            Part("How do I clear it?", explain.How));
        var card = Card(content, new Thickness(16));
        card.Width = 380;
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, Opacity = 0.25, ShadowDepth = 2 };
        card.Margin = new Thickness(4, 4, 12, 12);
        popup.Child = card;
        button.Click += (_, _) => popup.IsOpen = !popup.IsOpen;
        return button;

        static StackPanel Part(string heading, string text) =>
            Column(4, Text(heading, 13, FontWeights.SemiBold), Text(text, 13, wrap: true));
    }

    /// <summary>A small horizontal bar showing a fraction.</summary>
    public static Grid ShareBar(double fraction, double width = 60, double height = 6)
    {
        var grid = new Grid { Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        var track = new Border { CornerRadius = new CornerRadius(height / 2) };
        track.SetResourceReference(Border.BackgroundProperty, "ControlStrongFillColorDisabledBrush");
        var fill = new Border
        {
            CornerRadius = new CornerRadius(height / 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = width * Math.Clamp(fraction, 0, 1),
        };
        fill.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
        grid.Children.Add(track);
        grid.Children.Add(fill);
        return grid;
    }

    public static bool Confirm(Window owner, string question, string detail, string action = "Move to Recycle Bin") =>
        MessageBox.Show(owner, $"{question}\n\n{detail}", action, MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel)
            == MessageBoxResult.OK;

    public static string Plural(int count, string one, string many) => $"{Format.Number(count)} {(count == 1 ? one : many)}";
}
