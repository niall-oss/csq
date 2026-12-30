using System.Text;
using Csq.Loading;

namespace Csq.Query;

/// <param name="Targets">Symbols, or for an outline also files.</param>
internal sealed record SourceOptions(IReadOnlyList<string> Targets, string? Project = null, bool All = false);

internal sealed record Answer(string Text, int ExitCode = ExitCodes.Ok)
{
    /// <summary>Answers each target, so that one wrong name doesn't cost the answers to the others.</summary>
    public static async Task<Answer> ForEachAsync(CurrentSolution current, IReadOnlyList<string> targets, Func<string, Task<string>> answer)
    {
        var output = new StringBuilder();
        var exitCode = ExitCodes.Ok;
        foreach (var target in targets)
        {
            if (output.Length > 0)
                output.Append('\n');
            try
            {
                output.Append(await answer(target));
            }
            catch (CsqException e)
            {
                output.Append(e.Message).Append('\n');
                exitCode = Math.Max(exitCode, e.ExitCode);
            }
        }

        // A project that didn't load only matters here when it could hold what wasn't found.
        var warnings = exitCode == ExitCodes.Ok ? [] : current.Warnings;
        return new Answer(string.Concat(warnings.Select(w => w + "\n")) + output, exitCode);
    }
}
