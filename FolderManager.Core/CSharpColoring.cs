using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace FolderManager.Core;

/// <summary>
/// Classifies C# document spans independently of text storage and rendering.
/// </summary>
public sealed class CSharpColoring
{
    private SyntaxTree? tree;
    private string? previous;

    /// <summary>
    /// Uses an incremental syntax tree to classify the requested visible lines.
    /// </summary>
    public IReadOnlyList<SyntaxRun> Classify(string text, int from, int to, CancellationToken token = default)
    {
        var root = Root(text, token);
        from = Math.Clamp(from, 0, text.Length);
        var visible = TextSpan.FromBounds(from, Math.Clamp(to, from, text.Length));
        var result = new List<SyntaxRun>();
        foreach (var entry in root.DescendantTokens(node => node.FullSpan.IntersectsWith(visible)))
        {
            token.ThrowIfCancellationRequested();
            if (!entry.FullSpan.IntersectsWith(visible)) continue;
            SyntaxKind kind = entry.Kind();
            string kindName = kind.ToString();
            SyntaxStyle? style = kind switch
            {
                SyntaxKind.NumericLiteralToken => SyntaxStyle.Number,
                SyntaxKind.StringLiteralToken or SyntaxKind.CharacterLiteralToken or SyntaxKind.InterpolatedStringTextToken
                    => SyntaxStyle.String,
                SyntaxKind.IdentifierToken when IsType(entry) => SyntaxStyle.Type,
                _ when SyntaxFacts.IsKeywordKind(kind) => SyntaxStyle.Keyword,
                _ when kindName.Contains("String", StringComparison.Ordinal) => SyntaxStyle.String,
                _ => null
            };
            if (style is { } color) Add(entry.Span, color);
            foreach (var trivia in entry.LeadingTrivia.Concat(entry.TrailingTrivia))
            {
                if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) ||
                    trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
                    trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                {
                    Add(trivia.Span, SyntaxStyle.Comment);
                }
            }
        }

        return result;

        void Add(TextSpan span, SyntaxStyle style)
        {
            if (span.Intersection(visible) is { Length: > 0 } clipped)
            {
                result.Add(new(clipped.Start, clipped.Length, style));
            }
        }
    }

    private SyntaxNode Root(string text, CancellationToken token)
    {
        if (tree is null || previous is null)
        {
            tree = CSharpSyntaxTree.ParseText(text, cancellationToken: token);
        }
        else if (!ReferenceEquals(text, previous) && text != previous)
        {
            int head = 0;
            int common = Math.Min(text.Length, previous.Length);
            while (head < common && previous[head] == text[head]) head++;
            int tail = 0;
            while (tail < common - head && previous[^(tail + 1)] == text[^(tail + 1)]) tail++;
            var change = new TextChange(new TextSpan(head, previous.Length - head - tail),
                text.Substring(head, text.Length - head - tail));
            tree = tree.WithChangedText(tree.GetText(token).WithChanges(change));
        }

        previous = text;
        return tree.GetRoot(token);
    }

    private static bool IsType(SyntaxToken token) => token.Parent switch
    {
        BaseTypeDeclarationSyntax or TypeParameterSyntax => true,
        IdentifierNameSyntax identifier when identifier.Parent is VariableDeclarationSyntax declaration
            => declaration.Type == identifier,
        IdentifierNameSyntax identifier when identifier.Parent is ObjectCreationExpressionSyntax creation
            => creation.Type == identifier,
        IdentifierNameSyntax identifier when identifier.Parent is ParameterSyntax parameter
            => parameter.Type == identifier,
        _ => token.ValueText is { Length: > 0 } name && char.IsUpper(name[0])
    };
}
