using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csq.Query;

/// <summary>Writes one line for each declaration: its lines in the file, then its signature.</summary>
internal sealed class Outline
{
    private readonly StringBuilder output = new();
    private readonly SourceText text;

    private Outline(SourceText text) => this.text = text;

    public static string Of(SyntaxNode node, SourceText text)
    {
        var outline = new Outline(text);
        outline.Add(node, depth: 0);
        return outline.output.ToString();
    }

    /// <summary>Zero-based lines as the one-based range that a person or agent reads.</summary>
    public static string LineRange(int first, int last) => first == last ? $"{first + 1}" : $"{first + 1}-{last + 1}";

    private void Add(SyntaxNode node, int depth)
    {
        switch (node)
        {
            case CompilationUnitSyntax unit:
                AddTopLevelStatements(unit);
                AddAll(unit.Members, depth);
                break;
            case BaseNamespaceDeclarationSyntax ns:
                AddLine(LineOf(ns.SpanStart), LineOf(ns.SpanStart), Signature.Of(ns), depth);
                AddAll(ns.Members, depth);
                break;
            case EnumDeclarationSyntax type:
                AddSignature(type, depth);
                if (type.Members.Count > 0)
                    output.Append(' ', depth + 2).AppendJoin(", ", type.Members.Select(Signature.Of)).Append('\n');
                break;
            case TypeDeclarationSyntax type:
                AddSignature(type, depth);
                AddAll(type.Members, depth + 1);
                break;
            case GlobalStatementSyntax { Statement: LocalFunctionStatementSyntax function }:
                AddSignature(function, depth);
                break;
            case GlobalStatementSyntax or IncompleteMemberSyntax:
                break;
            default:
                AddSignature(node, depth);
                break;
        }
    }

    private void AddAll(IEnumerable<SyntaxNode> nodes, int depth)
    {
        foreach (var node in nodes)
            Add(node, depth);
    }

    private void AddTopLevelStatements(CompilationUnitSyntax unit)
    {
        var statements = unit.Members.OfType<GlobalStatementSyntax>().Where(s => s.Statement is not LocalFunctionStatementSyntax).ToList();
        if (statements.Count > 0)
            AddLine(LineOf(statements[0].SpanStart), LineOf(statements[^1].Span.End), "(top level)", depth: 0);
    }

    private void AddSignature(SyntaxNode node, int depth) =>
        AddLine(LineOf(Signature.StartOf(node)), LineOf(node.Span.End), Signature.Of(node), depth);

    private void AddLine(int first, int last, string signature, int depth) =>
        output.Append(' ', depth + 1).Append(LineRange(first, last)).Append(' ').Append(signature).Append('\n');

    private int LineOf(int position) => text.Lines.IndexOf(position);
}
