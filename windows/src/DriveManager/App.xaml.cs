using System.Windows;
using System.Windows.Threading;

namespace DriveManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        // "Restart as administrator" passes the drive or folder to scan again.
        string? scanPath = null;
        string? smokeTestFolder = null;
        for (var i = 0; i < e.Args.Length - 1; i++)
        {
            if (e.Args[i] == "--scan") scanPath = e.Args[i + 1];
            if (e.Args[i] == "--smoke-test") smokeTestFolder = e.Args[i + 1];
        }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (smokeTestFolder != null) SmokeTest.Run(window, smokeTestFolder);
        else if (scanPath != null) window.Model.Scan(scanPath);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (SmokeTest.OutputFolder is { } folder)
        {
            System.IO.File.AppendAllText(System.IO.Path.Combine(folder, "smoke-test.log"), "UNHANDLED: " + e.Exception + Environment.NewLine);
            Current.Shutdown(1);
            e.Handled = true;
            return;
        }
        MessageBox.Show(e.Exception.Message, "DriveManager ran into a problem", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
