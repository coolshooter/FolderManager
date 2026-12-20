using FolderManager.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.IntegrationTests;

/// <summary>
/// Verifies that standard Windows icons can be rendered by the WPF UI.
/// </summary>
[TestClass]
public sealed class ShellFileIconTests
{
    /// <summary>
    /// Windows can provide an icon for an existing file even without an app association.
    /// </summary>
    [TestMethod]
    [DataRow(".txt")]
    [DataRow(".slnx")]
    public async Task LoadAsyncReturnsFrozenIcon(string extension)
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{extension}");
        try
        {
            File.WriteAllText(path, extension == ".slnx" ? "<Solution />" : "Sample text");

            // Act
            var icon = await ShellFileIcon.LoadAsync(path, CancellationToken.None);

            // Assert
            Assert.IsNotNull(icon);
            Assert.IsTrue(icon.IsFrozen);
            Assert.IsGreaterThan(0, icon.PixelWidth);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
