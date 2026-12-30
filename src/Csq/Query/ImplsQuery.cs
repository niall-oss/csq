using System.Text;
using Csq.Loading;

namespace Csq.Query;

/// <summary>Lists what implements, overrides or derives from a symbol, at any depth.</summary>
internal sealed class ImplsQuery(IncompleteAnswerWarnings warnings)
{
    public Task<string> RunAsync(CurrentSolution current, ImplsOptions options, CancellationToken cancellation) =>
        warnings.AddToAsync(current, async () =>
        {
            var target = await SymbolResolver.ResolveAsync(current.Solution, options.Symbol, options.Project, cancellation);
            var found = await ImplementationFinder.FindAsync(current.Solution, target, cancellation);
            return Format(SymbolNames.Short(target.Primary), found, options, current);
        }, cancellation);

    private static string Format(string symbol, IReadOnlyList<Implementation> found, ImplsOptions options, CurrentSolution current)
    {
        var listed = found.Where(i => !i.Declaration.IsGenerated).ToList();
        var output = new StringBuilder(Listing.Heading(current, symbol, listed.Count, "implementation"));

        var shown = options.All ? listed : listed.Take(Listing.MaxShown).ToList();
        foreach (var file in shown.GroupBy(i => i.Declaration.Path))
        {
            output.Append(Paths.ForDisplay(file.Key, current.Directory)).Append('\n');
            foreach (var (declaration, type, _) in file)
            {
                var firstLine = declaration.Text.Lines.IndexOf(Signature.StartOf(declaration.Node));
                output.Append($" {Outline.LineRange(firstLine, declaration.LastLine)} ");
                output.Append(type is null ? "" : $"{type}: ").Append(Signature.Of(declaration.Node)).Append('\n');
            }
        }

        output.Append(Listing.Rest(listed.Skip(shown.Count).Select(i => i.ProjectName).ToList()));
        if (listed.Count < found.Count)
            output.Append($"not listed: {found.Count - listed.Count} in generated code\n");
        return output.ToString();
    }
}

internal sealed record ImplsOptions(string Symbol, string? Project = null, bool All = false);
