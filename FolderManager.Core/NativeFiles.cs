using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FolderManager.Core;

/// <summary>
/// Performs exclusive native transfers without copying app IDs or following directory junctions.
/// </summary>
internal static class NativeFiles
{
    private const string ExtendedPathPrefix = "\\\\?\\";
    private const string DestinationExistsMessage = "The destination already exists.";

    /// <summary>
    /// Copies a file or folder into a new destination.
    /// </summary>
    internal static void Copy(string source, string destination, bool file, bool preserveIds = false)
    {
        if (file)
        {
            File.Copy(source, destination);
            return;
        }

        if (File.Exists(destination) || Directory.Exists(destination))
        {
            throw new IOException(DestinationExistsMessage);
        }

        if (new DirectoryInfo(source).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException("Copying a junction or symbolic folder is not supported.");
        }

        CreateDirectoryExclusive(destination);
        try
        {
            foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
            {
                if (!preserveIds && entry.Name.Equals(NativePaths.SidecarDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Copy(entry.FullName, Path.Combine(destination, entry.Name), entry is FileInfo, preserveIds);
            }
        }
        catch
        {
            Directory.Delete(destination, recursive: true);
            throw;
        }
    }

    /// <summary>
    /// Creates a directory only if the destination does not already exist.
    /// </summary>
    internal static void CreateDirectoryExclusive(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (Directory.Exists(path))
            {
                throw new IOException(DestinationExistsMessage);
            }

            Directory.CreateDirectory(path);
            return;
        }

        string extended = path.StartsWith(ExtendedPathPrefix, StringComparison.Ordinal) ? path :
            path.StartsWith("\\\\", StringComparison.Ordinal) ? ExtendedPathPrefix + "UNC\\" + path[2..] :
            ExtendedPathPrefix + path;
        if (!CreateDirectory(extended, 0))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            throw new IOException($"Could not create {path}: {error.Message}", error);
        }
    }

    /// <summary>
    /// Moves a path, including across drives and case-only renames.
    /// </summary>
    internal static void Move(string source, string destination, bool file)
    {
        if (source.Equals(destination, StringComparison.OrdinalIgnoreCase))
        {
            string temporary = Path.Combine(Path.GetDirectoryName(source)!, Guid.NewGuid().ToString("N"));
            MoveEntry(source, temporary);
            try
            {
                MoveEntry(temporary, destination);
            }
            catch
            {
                MoveEntry(temporary, source);
                throw;
            }

            return;
        }

        if (file || string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase))
        {
            MoveEntry(source, destination);
            return;
        }

        Copy(source, destination, file: false, preserveIds: true);
        // Rename the source on its own volume before cleanup so a failed rename leaves it intact.
        string staging = Path.Combine(Path.GetDirectoryName(source)!, Guid.NewGuid().ToString("N"));
        try
        {
            Directory.Move(source, staging);
        }
        catch
        {
            Directory.Delete(destination, recursive: true);
            throw;
        }

        try
        {
            Directory.Delete(staging, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The complete copy is already at the destination; an inaccessible staging backup may remain.
        }

        void MoveEntry(string from, string to)
        {
            if (file)
            {
                File.Move(from, to);
            }
            else
            {
                Directory.Move(from, to);
            }
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(string path, nint attributes);
}
