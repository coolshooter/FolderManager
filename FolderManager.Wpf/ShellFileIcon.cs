using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FolderManager.Wpf;

/// <summary>
/// Loads Windows-associated file icons without blocking the item list.
/// </summary>
internal static class ShellFileIcon
{
    private static readonly Lazy<Task<Dispatcher>> Worker = new(StartWorker);

    /// <summary>
    /// Gets a frozen icon for an existing file, or null if no icon can be loaded.
    /// </summary>
    internal static async Task<BitmapSource?> LoadAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var dispatcher = await Worker.Value.WaitAsync(token).ConfigureAwait(false);
        return await dispatcher.InvokeAsync(() => Load(path), DispatcherPriority.Normal, token)
            .Task.ConfigureAwait(false);
    }

    private static Task<Dispatcher> StartWorker()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Some Windows icon associations, including Visual Studio's, require an STA thread.
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Windows file icons" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    }

    private static BitmapSource? Load(string path)
    {
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon is null)
            {
                return null;
            }

            var bitmap = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
            or ExternalException)
        {
            return null;
        }
    }
}
