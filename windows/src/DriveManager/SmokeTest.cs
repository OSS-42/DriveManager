using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DriveManager.Core;

namespace DriveManager;

/// <summary>
/// <c>DriveManager.exe --smoke-test &lt;folder&gt;</c>: opens the window, scans the user's folder,
/// goes through every screen and saves a picture of each into the folder, then quits. Nothing is
/// moved or deleted. CI runs it to check the app starts and draws on a real Windows machine.
/// Exits with 0 when every step worked, 1 otherwise.
/// </summary>
internal static class SmokeTest
{
    public static string? OutputFolder { get; private set; }

    public static async void Run(MainWindow window, string outputFolder)
    {
        OutputFolder = outputFolder;
        Directory.CreateDirectory(outputFolder);
        var log = new List<string>();
        var exitCode = 0;
        try
        {
            await Settle();
            Save(window, Path.Combine(outputFolder, "1-welcome.png"));
            log.Add("Welcome screen shown");

            var model = window.Model;
            model.Scan(model.Context.Home);
            var waited = 0;
            while (model.State != ScanModel.Phase.Done && waited < 600)
            {
                await Task.Delay(500);
                waited++;
            }
            if (model.Result is not { } result) throw new InvalidOperationException("The scan did not finish in 5 minutes");
            log.Add($"Scanned {result.Root.Name}: {Format.Bytes(result.TotalSize)} in {result.FileCount} files, {result.UnreadablePaths.Count} unreadable, {result.Duration.TotalSeconds:0.0} s");
            log.Add($"Health {model.Health?.Value}: {model.Health?.Note}");
            foreach (var suggestion in model.Suggestions)
            {
                log.Add($"  {suggestion.Rule.Level} {suggestion.Rule.Title}: {Format.Bytes(suggestion.Size)} in {suggestion.Items.Count} items, +{model.Points(suggestion)} pts");
            }
            await Settle();
            Save(window, Path.Combine(outputFolder, "2-overview.png"));

            model.CheckSystemFiles();
            waited = 0;
            while (model.IsCheckingSystem && waited < 120)
            {
                await Task.Delay(500);
                waited++;
            }
            log.Add($"Windows files: {model.SystemSuggestions?.Count ?? 0} suggestions, {model.CommandItems.Count} tool items");
            await Settle();
            Save(window, Path.Combine(outputFolder, "3-windows-files.png"));

            if (model.Suggestions.FirstOrDefault() is { } first)
            {
                model.ToggleSelection(first);
                await Settle();
                Save(window, Path.Combine(outputFolder, "4-selected.png"));
                log.Add($"Selected {first.Items.Count} items of {first.Rule.Title}");
            }

            window.InputBindings.OfType<System.Windows.Input.KeyBinding>()
                .First(b => b.Key == System.Windows.Input.Key.D2).Command.Execute(null);
            if (result.Root.Children.FirstOrDefault(c => c.IsDirectory) is { } folder) model.Select(folder);
            await Settle();
            Save(window, Path.Combine(outputFolder, "5-explore.png"));
            log.Add("Explore screen shown");

            var settings = new SettingsWindow(model.Settings) { Owner = window };
            settings.Show();
            await Settle();
            Save(settings, Path.Combine(outputFolder, "6-settings.png"));
            settings.Close();
            log.Add("Settings shown");
        }
        catch (Exception error)
        {
            log.Add("FAILED: " + error);
            exitCode = 1;
        }
        File.AppendAllLines(Path.Combine(outputFolder, "smoke-test.log"), log);
        Application.Current.Shutdown(exitCode);
    }

    /// <summary>Lets the window lay out and draw.</summary>
    private static async Task Settle()
    {
        await Task.Delay(800);
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Save(Window window, string path)
    {
        if (window.Content is not FrameworkElement content || content.ActualWidth < 1) return;
        var dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var draw = background.RenderOpen())
        {
            var brush = window.TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? Brushes.White;
            draw.DrawRectangle(brush, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }
        bitmap.Render(background);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
