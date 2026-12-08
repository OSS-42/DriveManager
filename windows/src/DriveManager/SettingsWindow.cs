using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using DriveManager.Core;

namespace DriveManager;

/// <summary>The Settings window (gear button, Ctrl+,): health score weights, which cleanup rules
/// run, and the rules.json file for your own rules.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly SettingsStore settings;
    private readonly StackPanel weightsPanel = new() { Margin = new Thickness(16) };
    private readonly StackPanel rulesPanel = new() { Margin = new Thickness(16) };

    public SettingsWindow(SettingsStore settings)
    {
        this.settings = settings;
        Title = "DriveManager Settings";
        Width = 620;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;

        var tabs = new TabControl { Margin = new Thickness(8) };
        tabs.Items.Add(new TabItem { Header = "Health score", Content = new ScrollViewer { Content = weightsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        tabs.Items.Add(new TabItem { Header = "Cleanup rules", Content = new ScrollViewer { Content = rulesPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        tabs.Items.Add(new TabItem { Header = "About", Content = About() });
        Content = tabs;
        BuildWeights();
        BuildRules();
    }

    private void BuildWeights()
    {
        weightsPanel.Children.Clear();
        var weights = settings.Weights;
        weightsPanel.Children.Add(Ui.Text("Points each part of the score is worth", 15, FontWeights.SemiBold));
        AddWeight("Free space", "How much of the drive is free.", weights.FreeSpace, v => weights with { FreeSpace = v });
        AddWeight("Junk", "How much the suggestions could free.", weights.Suggestions, v => weights with { Suggestions = v });
        AddWeight("Filling speed", "How fast used space goes up.", weights.Trend, v => weights with { Trend = v });
        AddWeight("Recycle Bin and Downloads", "How much sits in the Recycle Bin and Downloads.", weights.Housekeeping, v => weights with { Housekeeping = v });

        var total = (int)Math.Round(weights.Total);
        var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var restore = Ui.Button("Restore defaults", () =>
        {
            settings.SetWeights(new HealthWeights());
            BuildWeights();
        });
        DockPanel.SetDock(restore, Dock.Right);
        footer.Children.Add(restore);
        var totalText = Ui.Text(total == 100 ? "Total: 100" : $"Total: {total}. The score is meant to add up to 100.", secondary: total == 100);
        if (total != 100) totalText.Foreground = new System.Windows.Media.SolidColorBrush(Ui.LevelColor(SafetyLevel.Review));
        footer.Children.Add(totalText);
        weightsPanel.Children.Add(footer);
    }

    private void AddWeight(string title, string detail, double value, Func<double, HealthWeights> change)
    {
        var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var number = new TextBlock { Text = ((int)value).ToString(), Width = 32, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(number);
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 5,
            IsSnapToTickEnabled = true,
            Value = value,
            Width = 220,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 8, 0),
        };
        slider.ValueChanged += (_, e) => number.Text = ((int)e.NewValue).ToString();
        // Saved when the thumb is let go, so the suggestions are not redone on every step.
        slider.LostMouseCapture += (_, _) => Save();
        slider.KeyUp += (_, _) => Save();
        void Save()
        {
            if (Math.Abs(slider.Value - value) < 0.5) return;
            settings.SetWeights(change(slider.Value));
            BuildWeights();
        }
        DockPanel.SetDock(slider, Dock.Right);
        row.Children.Add(slider);
        row.Children.Add(Ui.Column(2, Ui.Text(title), Ui.Text(detail, 12, secondary: true, wrap: true)));
        weightsPanel.Children.Add(row);
    }

    private void BuildRules()
    {
        rulesPanel.Children.Clear();
        rulesPanel.Children.Add(Ui.Text("Your files", 15, FontWeights.SemiBold));
        foreach (var rule in SuggestionEngine.RulesWithOverrides(settings.RulesPath)) rulesPanel.Children.Add(RuleToggle(rule));
        var system = Ui.Text("Windows files", 15, FontWeights.SemiBold);
        system.Margin = new Thickness(0, 16, 0, 0);
        rulesPanel.Children.Add(system);
        foreach (var rule in SuggestionEngine.SystemRules) rulesPanel.Children.Add(RuleToggle(rule));

        var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var buttons = Ui.Row(8,
            Ui.Button("Edit rules.json", () =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("notepad.exe", $"\"{settings.EnsureRulesFile()}\"") { UseShellExecute = true });
                }
                catch (Exception)
                {
                    // Notepad is missing: the path is shown in the text next to the button.
                }
            }),
            Ui.Button("Reload", () =>
            {
                settings.ReloadRules();
                BuildRules();
            }));
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        var note = Ui.Text("Add your own rules, or change a built-in one by its id, in rules.json. Then click Reload.", 12, secondary: true, wrap: true);
        note.ToolTip = settings.RulesPath;
        note.Margin = new Thickness(0, 0, 12, 0);
        footer.Children.Add(note);
        rulesPanel.Children.Add(footer);
    }

    private UIElement RuleToggle(CleanupRule rule)
    {
        var box = new CheckBox
        {
            IsChecked = !settings.DisabledRules.Contains(rule.Id),
            Margin = new Thickness(0, 10, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Ui.Row(8, Ui.LevelBadge(rule.Level), Ui.Column(1, Ui.Text(rule.Title), Ui.Text(rule.Detail, 12, secondary: true, wrap: true))),
        };
        ((StackPanel)((StackPanel)box.Content).Children[1]).MaxWidth = 440;
        box.Checked += (_, _) => settings.SetEnabled(rule.Id, true);
        box.Unchecked += (_, _) => settings.SetEnabled(rule.Id, false);
        return box;
    }

    private static UIElement About()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        var icon = new System.Windows.Controls.Image { Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Left };
        try
        {
            icon.Source = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/AppIcon.ico"));
        }
        catch (Exception)
        {
            // No picture: the text is enough.
        }
        var panel = Ui.Column(8,
            icon,
            Ui.Text("DriveManager", 20, FontWeights.SemiBold),
            Ui.Text($"Version {version} for Windows", secondary: true),
            Ui.Text("See what takes space on your drive and clear it safely. Everything goes to the Recycle Bin, so you can always undo.", wrap: true),
            Ui.Text($"Settings, rules and the undo log are kept in {AppFolder.Path}.", 12, secondary: true, wrap: true));
        panel.Margin = new Thickness(16);
        return panel;
    }
}
