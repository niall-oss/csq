using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csq.Query;

/// <summary>What the syntax around a use says about it.</summary>
internal static class UseSyntax
{
    public static bool IsInDocComment(SyntaxNode node) =>
        node.AncestorsAndSelf().Any(n => n is DocumentationCommentTriviaSyntax);

    public static string EnclosingMember(SyntaxNode node) =>
        node.AncestorsAndSelf().Select(ancestor => NameOfMember(ancestor, node)).FirstOrDefault(name => name is not null) ?? "(file)";

    private static string? NameOfMember(SyntaxNode candidate, SyntaxNode use) => candidate switch
    {
        GlobalStatementSyntax => "(top level)",
        BaseTypeDeclarationSyntax or DelegateDeclarationSyntax => TypePath(candidate),
        MemberDeclarationSyntax member and not BaseNamespaceDeclarationSyntax => Join(TypePath(member.Parent), MemberName(member, use)),
        _ => null,
    };

    public static bool IsWrite(SyntaxNode node)
    {
        var target = node;
        while (target.Parent is { } parent && NamesTheSameTarget(parent, target))
            target = parent;

        return target.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left == target,
            PrefixUnaryExpressionSyntax prefix => prefix.RawKind is (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression,
            PostfixUnaryExpressionSyntax postfix => postfix.RawKind is (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression,
            ArgumentSyntax argument => argument.RefKindKeyword.RawKind is (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword,
            RefExpressionSyntax or NameEqualsSyntax { Parent: AttributeArgumentSyntax } => true,
            _ => false,
        };
    }

    /// <summary>Whether assigning to the parent assigns to this part of it, as in <c>(a.X, b) = …</c>.</summary>
    private static bool NamesTheSameTarget(SyntaxNode parent, SyntaxNode part) => parent switch
    {
        MemberAccessExpressionSyntax access => access.Name == part,
        PostfixUnaryExpressionSyntax postfix => postfix.RawKind == (int)SyntaxKind.SuppressNullableWarningExpression,
        ArgumentSyntax argument => argument.Parent is TupleExpressionSyntax,
        MemberBindingExpressionSyntax or ParenthesizedExpressionSyntax or TupleExpressionSyntax => true,
        _ => false,
    };

    /// <summary>The expression a member is accessed on; null when it is implicit or can't be told.</summary>
    public static ExpressionSyntax? ReceiverOf(SyntaxNode node) => node.Parent switch
    {
        MemberAccessExpressionSyntax access when access.Name == node => access.Expression,
        MemberBindingExpressionSyntax binding => binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>()
            .FirstOrDefault(c => c.WhenNotNull.Span.Contains(binding.Span))?.Expression,
        _ => null,
    };

    private static string TypePath(SyntaxNode? node) => string.Join('.', (node?.AncestorsAndSelf() ?? [])
        .Select(n => n switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier.Text,
            DelegateDeclarationSyntax type => type.Identifier.Text,
            _ => "",
        })
        .Where(name => name.Length > 0)
        .Reverse());

    private static string Join(string type, string member) => type.Length == 0 ? member : $"{type}.{member}";

    private static string MemberName(MemberDeclarationSyntax member, SyntaxNode node) => member switch
    {
        MethodDeclarationSyntax m => m.ExplicitInterfaceSpecifier + m.Identifier.Text,
        PropertyDeclarationSyntax p => p.ExplicitInterfaceSpecifier + p.Identifier.Text,
        EventDeclarationSyntax e => e.ExplicitInterfaceSpecifier + e.Identifier.Text,
        ConstructorDeclarationSyntax c => c.Identifier.Text,
        DestructorDeclarationSyntax d => "~" + d.Identifier.Text,
        IndexerDeclarationSyntax => "this",
        OperatorDeclarationSyntax o => "operator " + o.OperatorToken.Text,
        ConversionOperatorDeclarationSyntax c => "operator " + c.Type,
        BaseFieldDeclarationSyntax f => (node.FirstAncestorOrSelf<VariableDeclaratorSyntax>() ?? f.Declaration.Variables[0]).Identifier.Text,
        EnumMemberDeclarationSyntax e => e.Identifier.Text,
        _ => member.Kind().ToString(),
    };
}
