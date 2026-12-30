using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

namespace Csq.Query;

/// <param name="Type">The containing type of a member; null when the implementation is itself a type.</param>
internal sealed record Implementation(Declaration Declaration, string? Type, string ProjectName);

internal static class ImplementationFinder
{
    public static async Task<IReadOnlyList<Implementation>> FindAsync(Solution solution, ResolvedSymbol target, CancellationToken cancellation)
    {
        if (!CanBeImplemented(target.Primary))
            throw new CsqException($"error: nothing can implement or override {SymbolNames.Short(target.Primary)}; see its uses with csq refs");

        var targetKey = SymbolNames.KeyOf(target.Primary);
        var found = new List<Implementation>();
        foreach (var symbol in target.Symbols)
        {
            var implementations = symbol is INamedTypeSymbol type
                ? await FindTypesBelowAsync(type, solution, cancellation)
                : await FindMembersBelowAsync(symbol, solution, cancellation);
            foreach (var implementation in implementations.Where(i => !i.DeclaringSyntaxReferences.IsEmpty && SymbolNames.KeyOf(i) != targetKey))
                found.Add(await DescribeAsync(implementation, solution, cancellation));
        }

        // Projects that share a file, or build it for several frameworks, each report the same declaration.
        return found
            .OrderBy(i => i.ProjectName, StringComparer.Ordinal)
            .DistinctBy(i => (i.Declaration.Path.ToUpperInvariant(), i.Declaration.Node.SpanStart))
            .OrderBy(i => i.Declaration.Path, StringComparer.Ordinal).ThenBy(i => i.Declaration.Node.SpanStart)
            .ToList();
    }

    private static bool CanBeImplemented(ISymbol symbol) => symbol switch
    {
        INamedTypeSymbol type => type.TypeKind == TypeKind.Interface || type is { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false },
        _ => (symbol.IsAbstract || symbol.IsVirtual || symbol.IsOverride) && !symbol.IsSealed && !symbol.ContainingType.IsSealed,
    };

    private static async Task<IEnumerable<ISymbol>> FindTypesBelowAsync(INamedTypeSymbol type, Solution solution, CancellationToken cancellation)
    {
        if (type.TypeKind != TypeKind.Interface)
            return await SymbolFinder.FindDerivedClassesAsync(type, solution, cancellationToken: cancellation);
        var interfaces = await SymbolFinder.FindDerivedInterfacesAsync(type, solution, cancellationToken: cancellation);
        var implementing = await SymbolFinder.FindImplementationsAsync(type, solution, cancellationToken: cancellation);
        return interfaces.Concat(implementing);
    }

    private static async Task<IEnumerable<ISymbol>> FindMembersBelowAsync(ISymbol member, Solution solution, CancellationToken cancellation)
    {
        if (member.ContainingType.TypeKind != TypeKind.Interface)
            return await SymbolFinder.FindOverridesAsync(member, solution, cancellationToken: cancellation);

        var found = new List<ISymbol>();
        foreach (var implementation in await SymbolFinder.FindImplementationsAsync(member, solution, cancellationToken: cancellation))
        {
            found.Add(implementation);
            found.AddRange(await SymbolFinder.FindOverridesAsync(implementation, solution, cancellationToken: cancellation));
        }
        return found;
    }

    private static async Task<Implementation> DescribeAsync(ISymbol symbol, Solution solution, CancellationToken cancellation)
    {
        var project = solution.GetProject(symbol.ContainingAssembly, cancellation)!;
        var name = SymbolResolver.BaseName(project);
        var declarations = await Declarations.FindAsync(solution, new ResolvedSymbol([symbol], name), cancellation);
        return new Implementation(
            declarations.Parts.FirstOrDefault(p => p.NamesBases) ?? declarations.Parts[0],
            symbol is INamedTypeSymbol ? null : SymbolNames.Short(symbol.ContainingType),
            name);
    }
}
