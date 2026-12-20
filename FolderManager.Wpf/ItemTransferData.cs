using System.IO;
using System.Windows;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Exchanges native workspace items using the Windows Shell clipboard and drag formats.
/// </summary>
internal static class ItemTransferData
{
    private const string PreferredDropEffect = "Preferred DropEffect";

    /// <summary>
    /// Creates a payload for the selected native items. Virtual entries never export their targets.
    /// </summary>
    internal static DataObject Create(IEnumerable<WorkspaceItem> items, bool move = false)
    {
        var data = new DataObject();
        string[] paths = items.Where(item => !item.Missing && (item.Kind is ItemKind.File or ItemKind.Folder) &&
                item.Path is not null && !NativePaths.IsRoot(item.Path))
            .Select(item => item.Path!).ToArray();
        if (paths.Length > 0)
        {
            data.SetData(DataFormats.FileDrop, paths, autoConvert: false);
            var effect = move ? DragDropEffects.Move : DragDropEffects.Copy;
            data.SetData(PreferredDropEffect, new MemoryStream(BitConverter.GetBytes((int)effect)),
                autoConvert: false);
        }

        return data;
    }

    /// <summary>
    /// Reads the native paths supplied by a Windows Shell source.
    /// </summary>
    internal static string[] ReadPaths(IDataObject data) =>
        data.GetData(DataFormats.FileDrop, autoConvert: false) as string[] ?? [];

    /// <summary>
    /// Resolves distinct absolute paths from Explorer or another file-transfer source.
    /// Rejects missing items and filesystem roots before starting a transfer.
    /// </summary>
    internal static WorkspaceItem[] ResolvePaths(IEnumerable<string> paths)
    {
        return paths.Select(path =>
        {
            if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
            {
                throw new IOException("The transfer contains an invalid file or folder path.");
            }

            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }).Distinct(StringComparer.OrdinalIgnoreCase).Select(path =>
        {
            if (NativePaths.IsRoot(path))
            {
                throw new IOException("Select files or folders inside the drive, rather than the drive itself.");
            }

            var kind = Directory.Exists(path) ? ItemKind.Folder : File.Exists(path) ? ItemKind.File :
                throw new IOException($"The source no longer exists: {path}");
            return new WorkspaceItem(null, NativePaths.Name(path), kind, path);
        }).ToArray();
    }

    /// <summary>
    /// Reads the Shell's four-byte preferred drop effect. Unspecified or ambiguous effects copy.
    /// </summary>
    internal static bool IsMove(IDataObject data)
    {
        return data.GetData(PreferredDropEffect, autoConvert: false) is MemoryStream effect &&
            effect.Length >= sizeof(int) && BitConverter.ToInt32(effect.ToArray()) == (int)DragDropEffects.Move;
    }
}
