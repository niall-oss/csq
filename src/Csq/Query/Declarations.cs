using Csq.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csq.Query;

internal sealed record Declaration(string Path, SyntaxNode Node, SourceText Text, bool IsGenerated)
{
    public int FirstLine { get; } = FirstLineOf(Node, Text);

    public int LastLine { get; } = Text.Lines.IndexOf(Node.Span.End);

    /// <summary>Whether this part of a type is one that says what the type derives from.</summary>
    public bool NamesBases => Node is BaseTypeDeclarationSyntax { BaseList: not null };

    public int LineCount => LastLine - FirstLine + 1;

    private static int FirstLineOf(SyntaxNode node, SourceText text)
    {
        var line = text.Lines.IndexOf(node.SpanStart);
        while (line > 0 && text.Lines[line - 1].ToString().TrimStart().StartsWith("//", StringComparison.Ordinal))
            line--;
        return line;
    }
}

/// <param name="Generated">How many further parts a generator wrote.</param>
internal sealed record FoundDeclarations(IReadOnlyList<Declaration> Parts, int Generated);

internal static class Declarations
{
    public static async Task<FoundDeclarations> FindAsync(Solution solution, ResolvedSymbol target, CancellationToken cancellation)
    {
        var written = new List<Declaration>();
        var generated = new List<Declaration>();
        foreach (var reference in target.Symbols.SelectMany(WithOtherPart).SelectMany(s => s.DeclaringSyntaxReferences))
        {
            var node = WholeDeclarationOf(await reference.GetSyntaxAsync(cancellation));
            var document = solution.GetDocument(reference.SyntaxTree);
            var isGenerated = document is null or SourceGeneratedDocument || BuildOutput.Holds(document);
            (isGenerated ? generated : written).Add(new Declaration(
                reference.SyntaxTree.FilePath, node, await reference.SyntaxTree.GetTextAsync(cancellation), isGenerated));
        }

        var parts = Distinct(written);
        var generatedParts = Distinct(generated);
        if (parts.Count + generatedParts.Count == 0)
            throw new CsqException($"error: {SymbolNames.Short(target.Primary)} is implicit, so it has no source", ExitCodes.SymbolNotResolved);
        return parts.Count > 0 ? new FoundDeclarations(parts, generatedParts.Count) : new FoundDeclarations(generatedParts, 0);
    }

    private static IEnumerable<ISymbol> WithOtherPart(ISymbol symbol)
    {
        ISymbol?[] parts = symbol switch
        {
            IMethodSymbol method => [method, method.PartialDefinitionPart, method.PartialImplementationPart],
            IPropertySymbol property => [property, property.PartialDefinitionPart, property.PartialImplementationPart],
            _ => [symbol],
        };
        return parts.OfType<ISymbol>();
    }

    private static SyntaxNode WholeDeclarationOf(SyntaxNode node) =>
        node is VariableDeclaratorSyntax ? node.FirstAncestorOrSelf<BaseFieldDeclarationSyntax>() ?? node : node;

    /// <summary>Counts a declaration once when several projects or target frameworks compile its file.</summary>
    private static List<Declaration> Distinct(List<Declaration> parts) => parts
        .DistinctBy(p => (p.Path.ToUpperInvariant(), p.Node.SpanStart))
        .OrderBy(p => p.Path, StringComparer.Ordinal).ThenBy(p => p.Node.SpanStart)
        .ToList();
}
