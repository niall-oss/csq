using System.Text;
using Csq.Loading;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csq.Query;

/// <summary>Prints the source of declarations, unshortened so that it can be edited from the answer.</summary>
internal static class ShowQuery
{
    private const int MaxTypeLines = 150;

    public static Task<Answer> RunAsync(CurrentSolution current, SourceOptions options, CancellationToken cancellation) =>
        Answer.ForEachAsync(current, options.Targets, async symbol =>
        {
            var target = await SymbolResolver.ResolveAsync(current.Solution, symbol, options.Project, cancellation);
            var found = await Declarations.FindAsync(current.Solution, target, cancellation);
            return Format(SymbolNames.Short(target.Primary), found, options.All, current.Directory);
        });

    private static string Format(string name, FoundDeclarations found, bool all, string directory)
    {
        var output = new StringBuilder();
        var lineCount = found.Parts.Sum(p => p.LineCount);
        if (!all && lineCount > MaxTypeLines && found.Parts.Any(p => p.Node is BaseTypeDeclarationSyntax))
        {
            output.Append($"{name}  {lineCount} lines, so only outlined: show its members, or all of it with --all\n");
            output.Append(OutlineQuery.Format(found, directory));
            return output.ToString();
        }

        foreach (var part in found.Parts)
        {
            output.Append($"{name}  {Paths.ForDisplay(part.Path, directory)}:{Outline.LineRange(part.FirstLine, part.LastLine)}\n");
            for (var line = part.FirstLine; line <= part.LastLine; line++)
                output.Append(part.Text.Lines[line].ToString()).Append('\n');
        }
        return output.Append(OutlineQuery.DescribeGenerated(found)).ToString();
    }
}
