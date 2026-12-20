using System.Text;
using FolderManager.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Verifies text I/O and paging boundaries using disposable files.
/// </summary>
[TestClass]
public sealed class TextTests
{
    /// <summary>
    /// Page boundaries preserve every character even through a long Unicode line.
    /// </summary>
    [TestMethod]
    public async Task LargeFileReassemblesWithoutBrokenCharacters()
    {
        // Arrange
        using var test = new TestWorkspace();
        var file = Path.Combine(test.Root.Path!, "long.log");
        var text = new string('a', TextDocument.PageBytes - 1) + "🌍" + new string('b', TextDocument.EditableBytes);
        await File.WriteAllTextAsync(file, text, new UTF8Encoding(true));

        // Act
        var document = await TextDocument.OpenAsync(file);
        var joined = new StringBuilder();
        for (long page = 0; page < document.PageCount; page++) joined.Append(await document.ReadPageAsync(page));

        // Assert
        Assert.IsTrue(document.IsPaged);
        Assert.AreEqual(text, joined.ToString());
    }

    /// <summary>
    /// Saving preserves the original encoding and refuses to overwrite a changed file.
    /// </summary>
    [TestMethod]
    public async Task SavePreservesBomAndChecksForExternalChanges()
    {
        // Arrange
        using var test = new TestWorkspace();
        var path = Path.Combine(test.Root.Path!, "document.txt");
        await File.WriteAllTextAsync(path, "initial\r\nline", Encoding.Unicode);
        var document = await TextDocument.OpenAsync(path);

        // Act
        await document.SaveAsync("saved\r\nline");
        byte[] bytes = await File.ReadAllBytesAsync(path);
        await File.AppendAllTextAsync(path, "modified outside the editor", Encoding.Unicode);

        // Assert
        CollectionAssert.AreEqual(Encoding.Unicode.GetPreamble(), bytes[..2]);
        Assert.AreEqual("saved\r\nline", Encoding.Unicode.GetString(bytes[2..]));
        await Assert.ThrowsExactlyAsync<IOException>(() => document.SaveAsync("Do not overwrite"));
    }
}
