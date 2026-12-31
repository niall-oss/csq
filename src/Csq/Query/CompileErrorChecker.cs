using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace Csq.Query;

/// <summary>Finds projects that don't compile, since the compiler can't resolve every name in them.</summary>
internal sealed class CompileErrorChecker
{
    private readonly ConcurrentDictionary<ProjectId, (string Version, ProjectErrors? Errors)> cache = new();

    private sealed record ProjectErrors(string ProjectName, int Count, Diagnostic First);

    public async Task<string?> DescribeAsync(Solution solution, string solutionDirectory, CancellationToken cancellation)
    {
        var results = new ConcurrentBag<ProjectErrors>();
        await Parallel.ForEachAsync(solution.Projects, cancellation, async (project, token) =>
        {
            if (await CheckAsync(project, token) is { } errors)
                results.Add(errors);
        });
        if (results.IsEmpty)
            return null;

        var byProject = results.OrderBy(r => r.ProjectName, StringComparer.Ordinal).ToList();
        var first = byProject.Select(p => p.First).OrderBy(d => d.Location.GetLineSpan().Path, StringComparer.Ordinal).First();
        var span = first.Location.GetLineSpan();
        var place = span.IsValid ? $"{Loading.Paths.ForDisplay(span.Path, solutionDirectory)}:{span.StartLinePosition.Line + 1} " : "";
        var projects = string.Join(", ", byProject.Take(5).Select(p => $"{p.ProjectName} ({p.Count})"));
        var rest = byProject.Count > 5 ? $" +{byProject.Count - 5} projects" : "";
        return $"warning: compile errors, so results may be missing: {projects}{rest}; first: {place}{first.Id} {first.GetMessage()}";
    }

    private async Task<ProjectErrors?> CheckAsync(Project project, CancellationToken cancellation)
    {
        var version = await VersionOfAsync(project, cancellation);
        if (cache.TryGetValue(project.Id, out var cached) && cached.Version == version)
            return cached.Errors;

        var compilation = await project.GetCompilationAsync(cancellation);
        var errors = compilation is null ? [] : compilation.GetDiagnostics(cancellation).Where(IsRealError).ToList();
        var result = errors.Count == 0 ? null : new ProjectErrors(project.Name, errors.Count, errors[0]);
        cache[project.Id] = (version, result);
        return result;
    }

    // Warnings raised to errors by the project don't stop the compiler resolving names.
    private static bool IsRealError(Diagnostic diagnostic) => diagnostic.DefaultSeverity == DiagnosticSeverity.Error;

    /// <summary>
    /// Changes when this project's own files change, or when the declarations it can see in other projects do. An edit
    /// inside a method body elsewhere leaves it alone, which spares rechecking every dependent project.
    /// </summary>
    private static async Task<string> VersionOfAsync(Project project, CancellationToken cancellation)
    {
        var own = await project.GetLatestDocumentVersionAsync(cancellation);
        var visible = await project.GetDependentSemanticVersionAsync(cancellation);
        var additional = await Task.WhenAll(project.AdditionalDocuments.Select(d => d.GetTextVersionAsync(cancellation)));
        return string.Join('|', additional.Append(own).Append(project.Version).Append(visible));
    }
}
