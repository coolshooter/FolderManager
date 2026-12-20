namespace FolderManager.Core;

/// <summary>
/// A colored span in the original, unmodified document text.
/// </summary>
public readonly record struct SyntaxRun(int Start, int Length, SyntaxStyle Style);
