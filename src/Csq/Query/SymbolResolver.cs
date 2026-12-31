using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;

namespace Csq.Query;

/// <param name="Symbols">The same declaration as each project and target framework sees it.</param>
internal sealed record ResolvedSymbol(IReadOnlyList<ISymbol> Symbols, string ProjectName)
{
    public ISymbol Primary => Symbols[0];
}

internal static class SymbolResolver
{
    private const int MaxListed = 10;

    public static async Task<ResolvedSymbol> ResolveAsync(Solution solution, string text, string? projectName, CancellationToken cancellation)
    {
        var query = SymbolQuery.Parse(text);
        if (projectName is not null && !solution.Projects.Any(p => IsNamed(p, projectName)))
            throw new CsqException($"error: no project named {projectName} in this solution");

        var matches = await FindAsync(solution, query, cancellation);
        if (projectName is not null)
            matches = matches.Where(m => IsNamed(m.Project, projectName)).ToList();

        var declarations = Merge(matches);
        return declarations.Count switch
        {
            1 => declarations[0],
            0 => throw await NotFoundAsync(solution, query, text, cancellation),
            _ => throw NotResolved($"error: '{text}' matches {declarations.Count} symbols; name one:", declarations),
        };
    }

    private sealed record Match(ISymbol Symbol, Project Project, string DeclaringFile, bool IsGenerated);

    private static bool IsNamed(Project project, string name) => BaseName(project).Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name without the target framework that Roslyn adds, as in <c>Lib(net8.0)</c>.</summary>
    public static string BaseName(Project project)
    {
        var suffix = project.Name.IndexOf('(');
        return suffix > 0 ? project.Name[..suffix] : project.Name;
    }

    private static async Task<List<Match>> FindAsync(Solution solution, SymbolQuery query, CancellationToken cancellation)
    {
        var matches = query.Last.Name is "this" || query.Last.Name.StartsWith("op_", StringComparison.Ordinal)
            ? await FindMembersOfTypeAsync(solution, query, m => SymbolNames.PathOf(m)[^1].Name == query.Last.Name, cancellation)
            : await FindDeclaredAsync(solution, query, cancellation);

        if (matches.Count == 0 && query.Segments.Count > 1 && query.Segments[^2].Name == query.Last.Name)
            matches = await FindMembersOfTypeAsync(solution, query, IsConstructor, cancellation);

        // `IFoo.Apply` also names each explicit implementation of it, but those have a longer name of their own.
        if (matches.Any(m => EndsWith(SymbolNames.PathOf(m.Symbol), query.Segments)))
            matches = matches.Where(m => EndsWith(SymbolNames.PathOf(m.Symbol), query.Segments)).ToList();

        if (query.Parameters is not null)
            matches = FilterByParameters(matches, query.Parameters);
        else if (query.Segments.Count == 1 && matches.Any(m => m.Symbol is INamedTypeSymbol))
            matches = matches.Where(m => m.Symbol is INamedTypeSymbol).ToList();

        // Generators often emit members named after the ones they read, and those aren't what was asked about.
        return matches.Any(m => !m.IsGenerated) ? matches.Where(m => !m.IsGenerated).ToList() : matches;
    }

    private static async Task<List<Match>> FindDeclaredAsync(Solution solution, SymbolQuery query, CancellationToken cancellation)
    {
        // An explicit implementation is declared under a dotted name, `IFoo.Apply`.
        var name = query.Last.Name;
        var explicitSuffix = "." + name;
        var found = await Task.WhenAll(solution.Projects.Select(async project =>
        {
            var symbols = await SymbolFinder.FindSourceDeclarationsAsync(
                project, n => n == name || n.EndsWith(explicitSuffix, StringComparison.Ordinal), SymbolFilter.TypeAndMember, cancellation);
            return symbols
                .Where(s => IsQueryable(s) && Matches(s, query.Segments))
                .SelectMany(s => ToMatches(s, project))
                .ToList();
        }));
        return found.SelectMany(m => m).ToList();
    }

    private static async Task<List<Match>> FindMembersOfTypeAsync(
        Solution solution, SymbolQuery query, Func<ISymbol, bool> filter, CancellationToken cancellation)
    {
        if (query.Segments.Count < 2)
            return [];
        var types = await FindDeclaredAsync(solution, new SymbolQuery(query.Segments.SkipLast(1).ToList(), null), cancellation);
        return types
            .Where(t => t.Symbol is INamedTypeSymbol)
            .SelectMany(t => ((INamedTypeSymbol)t.Symbol).GetMembers().Where(filter).Select(m => t with { Symbol = m }))
            .ToList();
    }

    private static bool IsConstructor(ISymbol symbol) =>
        symbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
        && (!constructor.IsImplicitlyDeclared || constructor.ContainingType.InstanceConstructors.All(c => c.IsImplicitlyDeclared));

    private static bool IsQueryable(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.MethodKind is MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation,
        INamedTypeSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol => true,
        _ => false,
    };

    private static bool Matches(ISymbol symbol, IReadOnlyList<QuerySegment> segments) =>
        EndsWith(SymbolNames.PathOf(symbol), segments) || EndsWith(SymbolNames.PathOf(symbol, withExplicitInterface: true), segments);

    private static bool EndsWith(List<(string Name, int Arity)> path, IReadOnlyList<QuerySegment> segments) =>
        segments.Count <= path.Count
        && path.TakeLast(segments.Count).Zip(segments).All(pair =>
            pair.First.Name == pair.Second.Name && (pair.Second.Arity is not { } arity || arity == pair.First.Arity));

    private static IEnumerable<Match> ToMatches(ISymbol symbol, Project project)
    {
        var files = symbol.DeclaringSyntaxReferences.Select(r => r.SyntaxTree).ToList();
        if (files.Count == 0)
            yield break;
        var written = files.Where(tree => project.GetDocument(tree) is not (null or SourceGeneratedDocument) and var document && !Loading.BuildOutput.Holds(document)).ToList();
        var declaring = (written.Count > 0 ? written : files).Select(tree => tree.FilePath).Min(StringComparer.Ordinal)!;
        yield return new Match(symbol, project, declaring, written.Count == 0);
    }

    private static List<Match> FilterByParameters(List<Match> matches, IReadOnlyList<string> wanted)
    {
        var exact = matches.Where(m => ParametersMatch(m.Symbol, wanted, spellings => spellings.Take(1))).ToList();
        return exact.Count > 0 ? exact : matches.Where(m => ParametersMatch(m.Symbol, wanted, spellings => spellings)).ToList();
    }

    private static bool ParametersMatch(ISymbol symbol, IReadOnlyList<string> wanted, Func<IEnumerable<string>, IEnumerable<string>> accepted)
    {
        var parameters = symbol switch
        {
            IMethodSymbol method => method.Parameters,
            IPropertySymbol property => property.Parameters,
            _ => default,
        };
        return !parameters.IsDefault
            && parameters.Length == wanted.Count
            && parameters.Zip(wanted).All(pair => accepted(SymbolNames.SpellingsOf(pair.First)).Any(s => WithoutSpaces(s) == WithoutSpaces(pair.Second)));
    }

    private static string WithoutSpaces(string text) => text.Replace(" ", "", StringComparison.Ordinal);

    /// <summary>Counts a declaration once when several target frameworks or linked files bring it into several projects.</summary>
    private static List<ResolvedSymbol> Merge(List<Match> matches)
    {
        var merged = new List<ResolvedSymbol>();
        foreach (var sameId in matches.GroupBy(m => DocumentationCommentId.CreateDeclarationId(m.Symbol)))
        {
            var groups = new List<List<Match>>();
            foreach (var match in sameId)
            {
                var group = groups.FirstOrDefault(g => g.Any(m => IsSameDeclaration(m, match)));
                if (group is null)
                    groups.Add([match]);
                else
                    group.Add(match);
            }
            merged.AddRange(groups.Select(g => new ResolvedSymbol(g.Select(m => m.Symbol).ToList(), BaseName(g[0].Project))));
        }
        return merged
            .OrderBy(r => SymbolNames.Qualified(r.Primary), StringComparer.Ordinal)
            .ThenBy(r => r.ProjectName, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsSameDeclaration(Match left, Match right) =>
        Loading.Paths.Comparer.Equals(left.DeclaringFile, right.DeclaringFile)
        || (left.Project.FilePath is { } path && Loading.Paths.Comparer.Equals(path, right.Project.FilePath));

    private static async Task<CsqException> NotFoundAsync(Solution solution, SymbolQuery query, string text, CancellationToken cancellation)
    {
        var name = query.Last.Name;
        var similar = await Task.WhenAll(solution.Projects.Select(async project =>
        {
            var symbols = await SymbolFinder.FindSourceDeclarationsAsync(project, name, ignoreCase: true, SymbolFilter.TypeAndMember, cancellation);
            return symbols.Where(IsQueryable).SelectMany(s => ToMatches(s, project)).Where(m => !m.IsGenerated).ToList();
        }));
        var candidates = Merge(similar.SelectMany(s => s).ToList());
        return candidates.Count == 0
            ? new CsqException($"error: no symbol '{text}' is declared in this solution", ExitCodes.SymbolNotResolved)
            : NotResolved($"error: no symbol '{text}' is declared in this solution; similar:", candidates);
    }

    private static List<string> ShortestDistinctNames(List<ResolvedSymbol> candidates)
    {
        Func<ISymbol, string>[] styles = [s => SymbolNames.Short(s, withParameters: false), s => SymbolNames.Short(s), SymbolNames.Qualified];
        var styled = styles.Select(style => candidates.Select(c => style(c.Primary)).ToList()).ToList();
        return candidates
            .Select((_, i) => styled.FirstOrDefault(names => names.Count(n => n == names[i]) == 1)?[i] ?? styled[^1][i])
            .ToList();
    }

    private static CsqException NotResolved(string heading, List<ResolvedSymbol> candidates)
    {
        var message = new StringBuilder(heading);
        var names = ShortestDistinctNames(candidates);
        foreach (var (candidate, name) in candidates.Zip(names).Take(MaxListed))
        {
            message.Append("\n ").Append(name);
            if (names.Count(n => n == name) > 1)
                message.Append(" --project ").Append(candidate.ProjectName);
        }
        if (candidates.Count > MaxListed)
            message.Append($"\n +{candidates.Count - MaxListed} more");
        return new CsqException(message.ToString(), ExitCodes.SymbolNotResolved);
    }
}
