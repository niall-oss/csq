using System.Text;
using Csq.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csq.Query;

/// <summary>Lists what a file or type declares, without the bodies.</summary>
internal static class OutlineQuery
{
    public static Task<Answer> RunAsync(CurrentSolution current, SourceOptions options, CancellationToken cancellation) =>
        Answer.ForEachAsync(current, options.Targets, target => IsFile(target)
            ? OutlineFileAsync(current, target, cancellation)
            : OutlineTypeAsync(current, target, options.Project, cancellation));

    public static bool IsFile(string target) => target.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    public static string Format(FoundDeclarations found, string directory)
    {
        var output = new StringBuilder();
        foreach (var file in found.Parts.GroupBy(p => p.Path))
        {
            output.Append(Paths.ForDisplay(file.Key, directory)).Append('\n');
            foreach (var part in file)
                output.Append(Outline.Of(part.Node, part.Text));
        }
        return output.Append(DescribeGenerated(found)).ToString();
    }

    public static string DescribeGenerated(FoundDeclarations found) => found.Generated switch
    {
        0 => "",
        1 => "not shown: 1 generated part\n",
        var count => $"not shown: {count} generated parts\n",
    };

    private static async Task<string> OutlineTypeAsync(CurrentSolution current, string name, string? project, CancellationToken cancellation)
    {
        var target = await SymbolResolver.ResolveAsync(current.Solution, name, project, cancellation);
        if (target.Primary is not INamedTypeSymbol)
            throw new CsqException($"error: '{name}' isn't a type or a .cs file; see its source with csq show");
        return Format(await Declarations.FindAsync(current.Solution, target, cancellation), current.Directory);
    }

    private static async Task<string> OutlineFileAsync(CurrentSolution current, string file, CancellationToken cancellation)
    {
        var matches = current.Solution.Projects
            .SelectMany(p => p.Documents)
            .Where(d => d.FilePath is { } path && Paths.EndsWith(path, file) && !BuildOutput.Holds(d))
            .DistinctBy(d => d.FilePath!, Paths.Comparer)
            .OrderBy(d => d.FilePath, StringComparer.Ordinal)
            .ToList();
        if (matches.Count == 0)
            throw new CsqException($"error: no file '{file}' in {Path.GetFileName(current.SolutionPath)}", ExitCodes.SymbolNotResolved);
        if (matches.Count > 1)
        {
            var paths = matches.Select(d => "\n " + Paths.ForDisplay(d.FilePath!, current.Directory));
            throw new CsqException($"error: '{file}' matches {matches.Count} files; name one:{string.Concat(paths)}", ExitCodes.SymbolNotResolved);
        }

        var root = (await matches[0].GetSyntaxRootAsync(cancellation))!;
        var outline = Outline.Of(root, await matches[0].GetTextAsync(cancellation));
        return $"{Paths.ForDisplay(matches[0].FilePath!, current.Directory)}\n{(outline.Length > 0 ? outline : " declares nothing\n")}";
    }
}
