using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;

namespace Csq.Query;

internal enum UseKind
{
    Written,
    Generated,
    DocComment,
}

/// <param name="Via">The interface or base type the call is made through.</param>
/// <param name="IsUncertain">The code doesn't compile here, so this is one of several symbols it could mean.</param>
internal sealed record Use(
    string Path, int Line, int Column, string Member, string Source, string ProjectName,
    UseKind Kind, string? Via, bool IsWrite, bool IsUncertain);

/// <param name="OutsideCaller">A library member through which code outside the solution can call the target.</param>
internal sealed record FoundUses(IReadOnlyList<Use> Uses, string? OutsideCaller);

internal static class ReferenceFinder
{
    public static async Task<FoundUses> FindAsync(Solution solution, ResolvedSymbol target, CancellationToken cancellation)
    {
        var dispatch = await VirtualDispatch.ForAsync(target, solution, cancellation);
        var targetKeys = target.Symbols.Select(SymbolNames.KeyOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var marksWrites = target.Primary is IPropertySymbol or IFieldSymbol;

        var found = new List<(ReferenceLocation Location, string? Via)>();
        foreach (var symbol in target.Symbols)
        {
            foreach (var referenced in await SymbolFinder.FindReferencesAsync(symbol, solution, cancellation))
            {
                var via = dispatch?.RouteThrough(referenced.Definition);
                if (via is not null || IsTarget(referenced.Definition, target.Primary, targetKeys))
                    found.AddRange(referenced.Locations.Select(location => (location, via)));
            }
        }

        var uses = new ConcurrentBag<Use>();
        await Parallel.ForEachAsync(found.GroupBy(f => f.Location.Document.Id), cancellation, async (inDocument, token) =>
        {
            var document = inDocument.First().Location.Document;
            var root = (await document.GetSyntaxRootAsync(token))!;
            var text = await document.GetTextAsync(token);
            SemanticModel? model = null;
            foreach (var (location, via) in inDocument)
            {
                var node = root.FindNode(location.Location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);
                if (via is not null && !location.IsImplicit)
                {
                    model ??= (await document.GetSemanticModelAsync(token))!;
                    if (!dispatch!.CanReach(node, model, token))
                        continue;
                }
                uses.Add(Describe(location, document, node, text, via, marksWrites));
            }
        });

        // Projects that share a file, or build it for several frameworks, each report the same place.
        var distinct = uses
            .GroupBy(u => (Path: u.Path.ToUpperInvariant(), u.Line, u.Column))
            .Select(same => same.OrderBy(u => u.Via is not null).ThenBy(u => u.ProjectName, StringComparer.Ordinal).First())
            .OrderBy(u => u.Path, StringComparer.Ordinal).ThenBy(u => u.Line).ThenBy(u => u.Column)
            .ToList();
        return new FoundUses(distinct, dispatch?.OutsideCaller);
    }

    private static bool IsTarget(ISymbol definition, ISymbol target, HashSet<string> targetKeys)
    {
        if (SymbolNames.KeyOf(definition) is { } key && targetKeys.Contains(key))
            return true;
        return definition switch
        {
            // `new Foo()` refers to the constructor, and is still a use of the type.
            IMethodSymbol { MethodKind: MethodKind.Constructor } constructor when target is INamedTypeSymbol =>
                SymbolNames.KeyOf(constructor.ContainingType) is { } typeKey && targetKeys.Contains(typeKey),
            // `new Point(X: 1)` sets the property of a positional record by its parameter's name.
            IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } } =>
                target is IPropertySymbol { ContainingType.IsRecord: true },
            _ => false,
        };
    }

    private static Use Describe(ReferenceLocation location, Document document, SyntaxNode node, SourceText text, string? via, bool marksWrites)
    {
        var span = location.Location.SourceSpan;
        var position = text.Lines.GetLinePosition(span.Start);
        var path = document.FilePath ?? document.Name;
        var line = position.Line;
        var column = position.Character;
        var member = UseSyntax.EnclosingMember(node);
        var source = text.Lines[line].ToString();
        var kind = UseSyntax.IsInDocComment(node) ? UseKind.DocComment
            : document is SourceGeneratedDocument || Loading.BuildOutput.Holds(document) ? UseKind.Generated
            : UseKind.Written;

        if (kind == UseKind.Generated && FindInMarkup(location.Location) is { } markup)
        {
            path = markup.Path;
            line = markup.Start.Line;
            column = markup.Start.Character;
            member = Path.GetFileNameWithoutExtension(path);
            source = File.ReadLines(path).ElementAtOrDefault(line) ?? "";
            kind = UseKind.Written;
        }

        var isWrite = marksWrites && (UseSyntax.IsWrite(node) || node.Parent is NameColonSyntax { Parent: ArgumentSyntax });
        var isUncertain = location.IsCandidateLocation && location.CandidateReason is not (CandidateReason.None or CandidateReason.MemberGroup);
        return new Use(path, line + 1, column, member, UseSource.Shorten(source, column), SymbolResolver.BaseName(document.Project), kind, via, isWrite, isUncertain);
    }

    /// <summary>Razor compiles markup to generated C#, and records which line of the markup each piece came from.</summary>
    private static (string Path, LinePosition Start)? FindInMarkup(Location location)
    {
        var mapped = location.GetMappedLineSpan();
        return mapped.HasMappedPath && Path.GetExtension(mapped.Path).ToLowerInvariant() is ".razor" or ".cshtml" && File.Exists(mapped.Path)
            ? (mapped.Path, mapped.StartLinePosition)
            : null;
    }
}
