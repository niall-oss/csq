using Microsoft.CodeAnalysis;

namespace Csq.Query;

internal static class SymbolNames
{
    private static readonly SymbolDisplayFormat ParameterFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat QualifiedParameterFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    /// <summary>Identifies a symbol across projects and target frameworks, where Roslyn has separate instances of it.</summary>
    public static string? KeyOf(ISymbol symbol) =>
        DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition) is { } id
            ? $"{id}|{symbol.ContainingAssembly?.Name}"
            : null;

    /// <summary>Container and name parts from the outside in, in the syntax that <see cref="SymbolQuery"/> reads.</summary>
    public static List<(string Name, int Arity)> PathOf(ISymbol symbol, bool withExplicitInterface = false)
    {
        var path = new List<(string, int)> { (SimpleNameOf(symbol), ArityOf(symbol)) };
        if (withExplicitInterface && ExplicitInterfaceOf(symbol) is { } explicitInterface)
            path.Insert(0, (explicitInterface.Name, explicitInterface.Arity));
        for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
        {
            // An `extension(...)` block is a container without a name.
            if (type.Name.Length > 0 && !type.IsExtension)
                path.Insert(0, (type.Name, type.Arity));
        }
        for (var ns = symbol.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
            path.Insert(0, (ns.Name, 0));
        return path;
    }

    public static string Qualified(ISymbol symbol) => Join(PathOf(symbol, withExplicitInterface: true)) + ParametersOf(symbol);

    /// <summary>The name without its namespace.</summary>
    public static string Short(ISymbol symbol, bool withParameters = true) =>
        Join(PathOf(symbol, withExplicitInterface: true).Skip(NamespaceDepth(symbol))) + (withParameters ? ParametersOf(symbol) : "");

    /// <summary>The spellings a caller may use for a parameter, from the one csq prints to the loosest.</summary>
    public static IEnumerable<string> SpellingsOf(IParameterSymbol parameter)
    {
        var modifier = ModifierOf(parameter);
        var printed = parameter.Type.ToDisplayString(ParameterFormat);
        yield return modifier + printed;
        yield return printed;
        yield return parameter.Type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(ParameterFormat.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes));
        yield return parameter.Type.ToDisplayString(QualifiedParameterFormat);
        yield return parameter.Type.ToDisplayString(QualifiedParameterFormat.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes));
        yield return parameter.Type.Name;
    }

    private static INamedTypeSymbol? ExplicitInterfaceOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { ExplicitInterfaceImplementations: [var m, ..] } => m.ContainingType,
        IPropertySymbol { ExplicitInterfaceImplementations: [var p, ..] } => p.ContainingType,
        IEventSymbol { ExplicitInterfaceImplementations: [var e, ..] } => e.ContainingType,
        _ => null,
    };

    private static string SimpleNameOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } constructor => constructor.ContainingType.Name,
        IPropertySymbol { IsIndexer: true } => "this",
        _ => symbol.Name[(symbol.Name.LastIndexOf('.') + 1)..],
    };

    private static int ArityOf(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol type => type.Arity,
        IMethodSymbol method => method.Arity,
        _ => 0,
    };

    private static int NamespaceDepth(ISymbol symbol)
    {
        var depth = 0;
        for (var ns = symbol.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
            depth++;
        return depth;
    }

    private static string Join(IEnumerable<(string Name, int Arity)> parts) =>
        string.Join('.', parts.Select(p => p.Arity == 0 ? p.Name : $"{p.Name}<{new string(',', p.Arity - 1)}>"));

    private static string ParametersOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => $"({List(method.Parameters)})",
        IPropertySymbol { IsIndexer: true } indexer => $"[{List(indexer.Parameters)}]",
        _ => "",
    };

    private static string List(IEnumerable<IParameterSymbol> parameters) =>
        string.Join(", ", parameters.Select(p => ModifierOf(p) + p.Type.ToDisplayString(ParameterFormat)));

    private static string ModifierOf(IParameterSymbol parameter) => parameter.RefKind switch
    {
        RefKind.Ref => "ref ",
        RefKind.Out => "out ",
        RefKind.In => "in ",
        RefKind.RefReadOnlyParameter => "ref readonly ",
        RefKind.None => "",
    };
}
