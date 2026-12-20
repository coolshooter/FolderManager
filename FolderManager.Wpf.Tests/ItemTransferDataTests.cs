using System.IO;
using System.Windows;
using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Wpf.Tests;

/// <summary>
/// Tests Windows file transfer payloads without accessing the system clipboard or the filesystem.
/// </summary>
[TestClass]
public sealed class ItemTransferDataTests
{
    /// <summary>
    /// Only transferable native paths reach Windows, even when the selection includes links.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExportIncludesOnlyNativeFilesAndFolders(bool move)
    {
        // Arrange
        WorkspaceItem[] items =
        [
            new(null, "Notes.txt", ItemKind.File, @"C:\Source\Notes.txt"),
            new(null, "Reports", ItemKind.Folder, @"C:\Source\Reports"),
            new(null, "C:\\", ItemKind.Folder, @"C:\"),
            new("category", "Projects", ItemKind.Category, null),
            new("category-link", "Projects link", ItemKind.CategoryLink, null, "category"),
            new("file-link", "Alias", ItemKind.FileLink, @"C:\Private\File.txt", "file"),
            new("folder-link", "Alias", ItemKind.FolderLink, @"C:\Private", "folder"),
            new(null, "Missing", ItemKind.Folder, @"C:\Missing", Missing: true)
        ];

        // Act
        var data = ItemTransferData.Create(items, move);

        // Assert
        CollectionAssert.AreEqual(new[] { @"C:\Source\Notes.txt", @"C:\Source\Reports" },
            ItemTransferData.ReadPaths(data));
        Assert.AreEqual(move, ItemTransferData.IsMove(data));
    }

    /// <summary>
    /// A virtual-only selection has no file drop format.
    /// </summary>
    [TestMethod]
    public void VirtualSelectionDoesNotAdvertiseFileDrop()
    {
        var data = ItemTransferData.Create([new("category", "Projects", ItemKind.Category, null)]);

        Assert.IsFalse(data.GetDataPresent(DataFormats.FileDrop, autoConvert: false));
    }

    /// <summary>
    /// An external file payload needs no Folder Manager format or drop-effect metadata.
    /// </summary>
    [TestMethod]
    public void ReadPathsAcceptsExternalFileDrop()
    {
        var data = new DataObject();
        string[] paths = [@"C:\Source\Notes.txt", @"C:\Source\Reports"];
        data.SetData(DataFormats.FileDrop, paths, autoConvert: false);

        CollectionAssert.AreEqual(paths, ItemTransferData.ReadPaths(data));
    }

    /// <summary>
    /// Relative paths and roots are rejected before the filesystem is queried.
    /// </summary>
    [TestMethod]
    [DataRow(@"Source\Notes.txt")]
    [DataRow(@"C:\")]
    public void ResolvePathsRejectsInvalidTransferSources(string path)
    {
        Assert.ThrowsExactly<IOException>(() => ItemTransferData.ResolvePaths([path]));
    }

    /// <summary>
    /// Only the Shell's explicit move effect requests a cut-and-paste move.
    /// </summary>
    [TestMethod]
    [DataRow(2, 4, true)]
    [DataRow(1, 4, false)]
    [DataRow(3, 4, false)]
    [DataRow(2, 1, false)]
    [DataRow(0, 0, false)]
    public void ReadShellEffectDefaultsToCopy(int effect, int size, bool expectedMove)
    {
        // Arrange
        var data = new DataObject();
        if (size > 0)
        {
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(effect)[..size]));
        }

        // Act
        bool move = ItemTransferData.IsMove(data);

        // Assert
        Assert.AreEqual(expectedMove, move);
    }
}
