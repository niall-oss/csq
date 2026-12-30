using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;

namespace Csq.Query;

/// <summary>The interface and base members through which a call can end up in the queried member.</summary>
internal sealed class VirtualDispatch
{
    private readonly Dictionary<string, string> routes = new(StringComparer.Ordinal);
    private readonly HashSet<string> targetTypeAndBases = new(StringComparer.Ordinal);
    private readonly string? targetType;
    private readonly bool targetIsInterface;

    private VirtualDispatch(ISymbol target)
    {
        targetType = SymbolNames.KeyOf(target.ContainingType);
        targetIsInterface = target.ContainingType.TypeKind == TypeKind.Interface;
        AddTypeAndBases(target.ContainingType);
    }

    public static async Task<VirtualDispatch?> ForAsync(ResolvedSymbol resolved, Solution solution, CancellationToken cancellation)
    {
        if (resolved.Primary is not (IMethodSymbol { MethodKind: not MethodKind.Constructor } or IPropertySymbol or IEventSymbol))
            return null;

        var dispatch = new VirtualDispatch(resolved.Primary);
        foreach (var target in resolved.Symbols)
        {
            var implementations = new List<ISymbol>();
            for (var member = target; member is not null; member = OverriddenBy(member))
            {
                implementations.Add(member.OriginalDefinition);
                if (!SymbolEqualityComparer.Default.Equals(member, target))
                    dispatch.AddRoute(member);
            }

            dispatch.AddInterfaceRoutes(target.ContainingType, implementations);

            // A derived class can implement an interface with a member it inherits from here.
            if (target.ContainingType is { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false })
            {
                foreach (var derived in await SymbolFinder.FindDerivedClassesAsync(target.ContainingType, solution, cancellationToken: cancellation))
                    dispatch.AddInterfaceRoutes(derived, implementations);
            }
        }
        return dispatch;
    }

    /// <summary>A member declared outside the solution that leads here, so code csq can't see may call it.</summary>
    public string? OutsideCaller { get; private set; }

    /// <returns>The type whose member the call names, or null when that member can't lead to the target.</returns>
    public string? RouteThrough(ISymbol definition) =>
        SymbolNames.KeyOf(definition) is { } key ? routes.GetValueOrDefault(key) : null;

    /// <summary>Whether a call through a base member can reach the target, judged by the static type it is made on.</summary>
    public bool CanReach(SyntaxNode node, SemanticModel model, CancellationToken cancellation)
    {
        var receiver = UseSyntax.ReceiverOf(node);
        if (receiver is BaseExpressionSyntax)
            return false;
        if (targetIsInterface || receiver is null)
            return true;
        if (model.GetTypeInfo(receiver, cancellation).Type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } type)
            return true;
        return targetTypeAndBases.Contains(SymbolNames.KeyOf(type)!) || TypeAndBases(type).Any(t => SymbolNames.KeyOf(t) == targetType);
    }

    private static ISymbol? OverriddenBy(ISymbol member) => member switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        IEventSymbol @event => @event.OverriddenEvent,
        _ => null,
    };

    private static IEnumerable<INamedTypeSymbol> TypeAndBases(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
            yield return current;
    }

    private void AddTypeAndBases(INamedTypeSymbol type)
    {
        foreach (var current in TypeAndBases(type))
            targetTypeAndBases.Add(SymbolNames.KeyOf(current)!);
    }

    private void AddInterfaceRoutes(INamedTypeSymbol type, List<ISymbol> implementations)
    {
        foreach (var member in type.AllInterfaces.SelectMany(i => i.GetMembers()))
        {
            if (type.FindImplementationForInterfaceMember(member) is { } implementation
                && implementations.Contains(implementation.OriginalDefinition, SymbolEqualityComparer.Default))
            {
                AddRoute(member);
            }
        }
    }

    private void AddRoute(ISymbol member)
    {
        if (SymbolNames.KeyOf(member) is { } key)
            routes.TryAdd(key, member.ContainingType.Name);
        if (member.DeclaringSyntaxReferences.IsEmpty)
            OutsideCaller ??= SymbolNames.Short(member, withParameters: false);
    }
}
