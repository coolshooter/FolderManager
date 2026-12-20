using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FolderManager.Core.Tests;

/// <summary>
/// Verifies context-aware C# coloring with synthetic source text.
/// </summary>
[TestClass]
public sealed class CSharpColoringTests
{
    /// <summary>
    /// A visible span inside a multiline comment or raw string retains its token role.
    /// </summary>
    [TestMethod]
    public void ColoringKeepsMultilineContext()
    {
        // Arrange
        var coloring = new CSharpColoring();
        const string text = "/* begin\ninside comment\n*/\nclass Foo { string s = \"\"\"\ninside string\n\"\"\"; }";
        int from = text.IndexOf("inside comment", StringComparison.Ordinal);

        // Act
        var runs = coloring.Classify(text, from, text.Length);

        // Assert
        Assert.IsTrue(runs.Any(run => run.Start == from && run.Style == SyntaxStyle.Comment));
        Assert.IsTrue(runs.Any(run => run.Style == SyntaxStyle.String &&
            text.Substring(run.Start, run.Length).Contains("inside string")));
        Assert.IsTrue(runs.Any(run => run.Style == SyntaxStyle.Type &&
            text.Substring(run.Start, run.Length) == "Foo"));
    }
}
