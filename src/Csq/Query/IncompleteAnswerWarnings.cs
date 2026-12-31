using Csq.Loading;

namespace Csq.Query;

/// <summary>Warns about projects that didn't load or don't compile, since a search of the whole solution can miss what is in them.</summary>
internal sealed class IncompleteAnswerWarnings
{
    private readonly CompileErrorChecker errorChecker = new();

    public async Task<string> AddToAsync(CurrentSolution current, Func<Task<string>> answer, CancellationToken cancellation)
    {
        var compileErrors = errorChecker.DescribeAsync(current.Solution, current.Directory, cancellation);
        try
        {
            var text = await answer();
            return Describe(current, await compileErrors) + text;
        }
        catch (CsqException e) when (e.ExitCode == ExitCodes.SymbolNotResolved)
        {
            throw new CsqException(Describe(current, await compileErrors) + e.Message, e.ExitCode);
        }
    }

    private static string Describe(CurrentSolution current, string? compileErrors) =>
        string.Concat(current.Warnings.Append(compileErrors).OfType<string>().Select(w => w + "\n"));
}
