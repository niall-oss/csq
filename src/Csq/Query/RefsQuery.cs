using System.Text;
using Csq.Loading;

namespace Csq.Query;

internal sealed record RefsOptions(string Symbol, string? Project = null, bool All = false, bool Generated = false, bool Docs = false);

internal sealed class RefsQuery(IncompleteAnswerWarnings warnings)
{
    public Task<string> RunAsync(CurrentSolution current, RefsOptions options, CancellationToken cancellation) =>
        warnings.AddToAsync(current, async () =>
        {
            var target = await SymbolResolver.ResolveAsync(current.Solution, options.Symbol, options.Project, cancellation);
            var found = await ReferenceFinder.FindAsync(current.Solution, target, cancellation);
            return Format(SymbolNames.Short(target.Primary), found, options, current);
        }, cancellation);

    private static string Format(string symbol, FoundUses found, RefsOptions options, CurrentSolution current)
    {
        var uses = found.Uses;
        var listed = uses.Where(u => IsListed(u.Kind, options)).ToList();
        var output = new StringBuilder(Listing.Heading(current, symbol, listed.Count, "use"));

        var lines = listed.GroupBy(u => (u.Path, u.Line)).Select(g => g.ToList()).ToList();
        var shown = options.All ? lines : lines.Take(Listing.MaxShown).ToList();
        foreach (var file in shown.GroupBy(line => line[0].Path))
        {
            output.Append(Paths.ForDisplay(file.Key, current.Directory)).Append('\n');
            foreach (var line in file)
                AppendLine(output, line);
        }

        output.Append(Listing.Rest(lines.Skip(shown.Count).SelectMany(l => l).Select(u => u.ProjectName).ToList()));
        AppendUnlisted(output, uses, options);
        if (listed.Count == 0 && found.OutsideCaller is { } outside)
            output.Append($"not unused: library code can call it as {outside}\n");
        return output.ToString();
    }

    private static bool IsListed(UseKind kind, RefsOptions options) => kind switch
    {
        UseKind.Generated => options.Generated,
        UseKind.DocComment => options.Docs,
        UseKind.Written => true,
    };

    private static void AppendLine(StringBuilder output, List<Use> uses)
    {
        var first = uses[0];
        output.Append($" {first.Line} {first.Member}: {first.Source}");
        foreach (var via in uses.Select(u => u.Via).OfType<string>().Distinct())
            output.Append($" [via {via}]");
        if (uses.Any(u => u.IsWrite))
            output.Append(" [write]");
        if (uses.Any(u => u.IsUncertain))
            output.Append(" [unresolved]");
        if (uses.Count > 1)
            output.Append($" [x{uses.Count}]");
        output.Append('\n');
    }

    private static void AppendUnlisted(StringBuilder output, IReadOnlyList<Use> uses, RefsOptions options)
    {
        var generated = uses.Count(u => u.Kind == UseKind.Generated);
        var docs = uses.Count(u => u.Kind == UseKind.DocComment);
        var parts = new List<string>();
        if (generated > 0 && !options.Generated)
            parts.Add($"{generated} in generated code (--generated)");
        if (docs > 0 && !options.Docs)
            parts.Add($"{docs} in doc comments (--docs)");
        if (parts.Count > 0)
            output.Append($"not listed: {string.Join(", ", parts)}\n");
    }
}
