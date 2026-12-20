using System.Windows;

namespace FolderManager.Wpf;

/// <summary>
/// The WPF application entry point.
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// Opens the workspace with an optional filesystem path supplied by Explorer.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? path = e.Args is ["--open", var requestedPath] ? requestedPath : null;
        MainWindow = new MainWindow(path);
        MainWindow.Show();
    }
}
