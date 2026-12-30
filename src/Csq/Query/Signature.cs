using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csq.Query;

/// <summary>A declaration on one line, without its attributes, comments and body.</summary>
internal static class Signature
{
    public static string Of(SyntaxNode node) => node switch
    {
        BaseFieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.ConstKeyword) =>
            UseSource.Shorten(TextOf(field, field.SemicolonToken.SpanStart), 0),
        BaseFieldDeclarationSyntax field =>
            $"{TextOf(field, field.Declaration.Type.Span.End)} {string.Join(", ", field.Declaration.Variables.Select(v => v.Identifier.Text))}",
        BasePropertyDeclarationSyntax property and not EventDeclarationSyntax =>
            $"{TextOf(property, EndOf(property))} {{ {AccessorsOf(property)} }}",
        _ => TextOf(node, EndOf(node)),
    };

    public static int StartOf(SyntaxNode node)
    {
        var attributes = node.ChildNodes().TakeWhile(n => n is AttributeListSyntax).LastOrDefault();
        return attributes is null ? node.SpanStart : attributes.GetLastToken().GetNextToken().SpanStart;
    }

    private static int EndOf(SyntaxNode node) => node switch
    {
        BaseTypeDeclarationSyntax type => FirstPresent(type, type.OpenBraceToken, type.SemicolonToken),
        NamespaceDeclarationSyntax ns => FirstPresent(ns, ns.OpenBraceToken),
        FileScopedNamespaceDeclarationSyntax ns => FirstPresent(ns, ns.SemicolonToken),
        ConstructorDeclarationSyntax { Initializer: { } initializer } => initializer.SpanStart,
        BaseMethodDeclarationSyntax method => StartOf(method, method.Body, method.ExpressionBody, method.SemicolonToken),
        LocalFunctionStatementSyntax function => StartOf(function, function.Body, function.ExpressionBody, function.SemicolonToken),
        PropertyDeclarationSyntax property => StartOf(property, property.AccessorList, property.ExpressionBody, property.SemicolonToken),
        IndexerDeclarationSyntax indexer => StartOf(indexer, indexer.AccessorList, indexer.ExpressionBody, indexer.SemicolonToken),
        EventDeclarationSyntax e => StartOf(e, e.AccessorList, null, e.SemicolonToken),
        DelegateDeclarationSyntax type => FirstPresent(type, type.SemicolonToken),
        _ => node.Span.End,
    };

    private static int StartOf(SyntaxNode node, SyntaxNode? body, SyntaxNode? expression, SyntaxToken semicolon) =>
        (body ?? expression)?.SpanStart ?? FirstPresent(node, semicolon);

    private static int FirstPresent(SyntaxNode node, params ReadOnlySpan<SyntaxToken> ends)
    {
        foreach (var end in ends)
        {
            if (end.RawKind != 0 && !end.IsMissing)
                return end.SpanStart;
        }
        return node.Span.End;
    }

    private static string AccessorsOf(BasePropertyDeclarationSyntax property) => property.AccessorList is { } list
        ? string.Join(' ', list.Accessors.Select(a => string.Concat(a.Modifiers.Select(m => m.Text + " ")) + a.Keyword.Text + ";"))
        : "get;";

    private static string TextOf(SyntaxNode node, int end)
    {
        var start = StartOf(node);
        var text = new StringBuilder();
        SyntaxToken previous = default;
        foreach (var token in node.DescendantTokens().Where(t => t.SpanStart >= start && t.Span.End <= end && !t.IsMissing))
        {
            var isApart = token.SpanStart > previous.Span.End
                && !previous.IsKind(SyntaxKind.OpenParenToken)
                && token.Kind() is not (SyntaxKind.CloseParenToken or SyntaxKind.CommaToken);
            if (text.Length > 0 && isApart)
                text.Append(' ');
            text.Append(token.Text);
            previous = token;
        }
        return text.ToString();
    }
}
