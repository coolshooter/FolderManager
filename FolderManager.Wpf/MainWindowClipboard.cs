using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class MainWindow
{
    private const string WorkspaceClipboardFormat = "FolderManager.ItemSelection";
    private sealed record ClipboardSelection(byte[] Token, IReadOnlyList<WorkspaceItem> Items, bool Move);
    private ClipboardSelection? clipboardSelection;

    private void StageSelection(bool move)
    {
        var items = active.View.Selection;
        WriteClipboardSelection(items, move);
        string label = items.Count == 1 ? items[0].Name : $"{items.Count} items";
        Status.Text = move ? $"Cut {label}. Paste to move." : $"Copied {label} to the clipboard.";
    }

    private void WriteClipboardSelection(IReadOnlyList<WorkspaceItem> items, bool move)
    {
        var token = Guid.NewGuid().ToByteArray();
        var data = ItemTransferData.Create(items, move);
        data.SetData(WorkspaceClipboardFormat, new MemoryStream(token), autoConvert: false);
        Clipboard.SetDataObject(data, copy: true);
        clipboardSelection = new(token, items, move);
    }

    private async Task PasteSelection()
    {
        var destination = active;
        var target = destination.Location;
        var data = Clipboard.GetDataObject();
        if (data is null)
        {
            Status.Text = "The clipboard does not contain items to paste.";
            return;
        }

        var local = clipboardSelection is { } selection && MatchesSelection(data, selection) ? selection : null;
        string[] paths = local is null ? ItemTransferData.ReadPaths(data) : [];
        bool move = local?.Move ?? ItemTransferData.IsMove(data);
        if (local is null && paths.Length == 0)
        {
            Status.Text = "The clipboard does not contain items to paste.";
            return;
        }

        var items = local?.Items ?? await ReadExternalItems(paths);

        if (items.Any(item => !item.IsLink && NativePaths.IsRoot(item.Path)))
        {
            throw new IOException("A drive root cannot be pasted. Select files or folders inside the drive.");
        }

        if (move && target.Path is null && items.Any(item => item.Kind is ItemKind.File or ItemKind.Folder))
        {
            throw new IOException("Choose a filesystem folder to move files or folders, or copy them to add links.");
        }

        var remaining = items.ToList();
        try
        {
            await Transfer(destination, target, items, move, confirm: false,
                onTransferred: move ? item => remaining.Remove(item) : null);
        }
        finally
        {
            if (move && remaining.Count < items.Count)
            {
                CompleteClipboardMove(local, paths, remaining);
            }
        }
    }

    private void CompleteClipboardMove(ClipboardSelection? local, string[] paths,
        IReadOnlyList<WorkspaceItem> remaining)
    {
        try
        {
            var current = Clipboard.GetDataObject();
            bool stillCurrent = current is not null && (local is not null ? MatchesSelection(current, local) :
                ItemTransferData.IsMove(current) && ItemTransferData.ReadPaths(current).SequenceEqual(paths));
            if (!stillCurrent)
            {
                return;
            }

            if (remaining.Count == 0)
            {
                Clipboard.Clear();
                clipboardSelection = null;
            }
            else
            {
                WriteClipboardSelection(remaining, move: true);
            }
        }
        catch (ExternalException)
        {
            // Another process may hold the clipboard. This does not undo completed moves.
            Status.Text = "Items moved, but the clipboard could not be updated.";
        }
    }

    private static bool MatchesSelection(IDataObject data, ClipboardSelection selection) =>
        data.GetData(WorkspaceClipboardFormat, autoConvert: false) is MemoryStream token &&
        token.ToArray().SequenceEqual(selection.Token);

    private async Task<WorkspaceItem[]> ReadExternalItems(string[] paths)
    {
        WorkspaceItem[] items = [];
        await WithBusy("Reading files and folders…", async () =>
            items = await Task.Run(() => ItemTransferData.ResolvePaths(paths)));
        return items;
    }
}
