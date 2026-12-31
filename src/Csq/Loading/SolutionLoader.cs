using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.VisualStudio.SolutionPersistence.Model;
using Microsoft.VisualStudio.SolutionPersistence.Serializer;

namespace Csq.Loading;

/// <param name="Warnings">Reasons this solution could give an incomplete answer.</param>
/// <param name="ExternalInputs">Files outside the source tree scan whose change means a reload: restore output, analyzers and libraries.</param>
internal sealed record LoadResult(Solution Solution, IReadOnlyList<string> Warnings, IReadOnlyList<string> ExternalInputs);

internal static partial class SolutionLoader
{
    public static async Task<IReadOnlyList<string>> ReadProjectPathsAsync(string solutionPath, CancellationToken cancellation)
    {
        var serializer = SolutionSerializers.GetSerializerByMoniker(solutionPath)
            ?? throw new CsqException($"error: {solutionPath} is not a solution file");
        try
        {
            var model = await serializer.OpenAsync(solutionPath, cancellation);
            var directory = Path.GetDirectoryName(solutionPath)!;
            return model.SolutionProjects
                .Select(p => Path.GetFullPath(p.FilePath.Replace('\\', Path.DirectorySeparatorChar), directory))
                .ToList();
        }
        catch (Exception e) when (e is SolutionException or IOException)
        {
            throw new CsqException($"error: can't read {solutionPath}: {e.Message}");
        }
    }

    public static async Task<LoadResult> LoadAsync(
        string solutionPath, IReadOnlyList<string> projectPaths, string repositoryRoot, CancellationToken cancellation)
    {
        var failures = new ConcurrentQueue<string>();
        var workspace = MSBuildWorkspace.Create();
        workspace.RegisterWorkspaceFailedHandler(failure =>
        {
            if (failure.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
                failures.Enqueue(failure.Diagnostic.Message);
        });

        var solution = await workspace.OpenSolutionAsync(solutionPath, cancellationToken: cancellation);
        var solutionDirectory = Path.GetDirectoryName(solutionPath)!;
        var warnings = DescribeLoadFailures(solution, projectPaths, failures, solutionDirectory);
        var externalInputs = projectPaths.Select(p => PackageRestorer.AssetsFileOf(p, repositoryRoot)).ToHashSet(Paths.Comparer);

        solution = await ReplaceAnalyzersAsync(solution, repositoryRoot, externalInputs, warnings, cancellation);
        solution = ReadRepositoryLibrariesIntoMemory(solution, repositoryRoot, externalInputs);
        solution = SkipNullableAnalysis(solution);
        return new LoadResult(solution, warnings, [.. externalInputs]);
    }

    /// <summary>Nullable analysis only yields warnings, which csq ignores, and takes about a third of the time to check for errors.</summary>
    private static Solution SkipNullableAnalysis(Solution solution)
    {
        foreach (var projectId in solution.ProjectIds)
        {
            if (solution.GetProject(projectId)!.ParseOptions is { } options)
                solution = solution.WithProjectParseOptions(projectId, options.WithFeatures(options.Features.Append(new("run-nullable-analysis", "never"))));
        }
        return solution;
    }

    private static List<string> DescribeLoadFailures(
        Solution solution, IReadOnlyList<string> projectPaths, IEnumerable<string> failures, string solutionDirectory)
    {
        var reasons = new Dictionary<string, string>(Paths.Comparer);
        foreach (var failure in failures)
        {
            var project = ProjectPathInMessage().Match(failure) is { Success: true } match ? match.Value : "";
            reasons.TryAdd(project, FirstLine(failure));
        }

        var loaded = solution.Projects.Where(p => p.DocumentIds.Count > 0).Select(p => p.FilePath!).ToHashSet(Paths.Comparer);
        foreach (var missing in projectPaths.Where(p => !loaded.Contains(p)))
            reasons.TryAdd(missing, File.Exists(missing) ? "not loaded as a C# project" : "the project file doesn't exist");

        return reasons
            .OrderBy(r => r.Key, StringComparer.Ordinal)
            .Select(r => r.Key == ""
                ? $"warning: a project failed to load, so results may be missing: {r.Value}"
                : Describe(Paths.ForDisplay(r.Key, solutionDirectory), r.Value))
            .ToList();

        static string Describe(string project, string reason) =>
            $"warning: {project} failed to load, so its results may be missing: {reason}. To fix, run: dotnet build {project}";
    }

    private static string FirstLine(string message)
    {
        var line = message.ReplaceLineEndings("\n").Split('\n')[0].TrimEnd('.', ' ');
        return line.Length <= 300 ? line : line[..300] + "…";
    }

    [GeneratedRegex(@"([A-Za-z]:)?[\\/][^'""<>|]*?\.\w*proj\b")]
    private static partial Regex ProjectPathInMessage();

    private static async Task<Solution> ReplaceAnalyzersAsync(
        Solution solution, string repositoryRoot, HashSet<string> externalInputs, List<string> warnings, CancellationToken cancellation)
    {
        var loader = new AnalyzerLoader(repositoryRoot);
        var paths = solution.Projects.SelectMany(p => p.AnalyzerReferences.Select(r => FullPathOf(r, p))).OfType<string>().Distinct(Paths.Comparer);
        var generators = new Dictionary<string, AnalyzerFileReference>(Paths.Comparer);
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            if (Paths.IsUnder(path, repositoryRoot))
            {
                // An analyzer that only reports diagnostics can't change an answer, so building it needn't cause a reload.
                var source = solution.Projects.FirstOrDefault(p => p.AssemblyName == Path.GetFileNameWithoutExtension(path));
                if (source is not null && !await DeclaresGeneratorAsync(source, cancellation))
                    continue;
                externalInputs.Add(path);
            }

            // Roslyn's reference search throws on an unresolved analyzer, so a missing one is left out.
            if (File.Exists(path))
                generators[path] = new AnalyzerFileReference(path, loader);
            else
                warnings.Add(DescribeMissingGenerator(path, solution, repositoryRoot));
        }

        foreach (var projectId in solution.ProjectIds)
        {
            var project = solution.GetProject(projectId)!;
            var kept = project.AnalyzerReferences
                .Select(r => FullPathOf(r, project) is { } path ? generators.GetValueOrDefault(path) : null)
                .OfType<AnalyzerReference>()
                .ToList();
            solution = solution.WithProjectAnalyzerReferences(projectId, kept);
        }
        return solution;
    }

    // A reference to a missing file keeps the path as the project file wrote it.
    private static string? FullPathOf(AnalyzerReference reference, Project project) =>
        reference.FullPath is { } path ? Path.GetFullPath(path, Path.GetDirectoryName(project.FilePath!)!) : null;

    private static string DescribeMissingGenerator(string path, Solution solution, string repositoryRoot)
    {
        var source = solution.Projects.FirstOrDefault(p => p.AssemblyName == Path.GetFileNameWithoutExtension(path));
        var fix = source is null ? "dotnet build" : $"dotnet build {Paths.ForDisplay(source.FilePath!, repositoryRoot)}";
        return $"warning: source generator {Path.GetFileName(path)} isn't built, so results may be missing. To fix, run: {fix}";
    }

    private static async Task<bool> DeclaresGeneratorAsync(Project project, CancellationToken cancellation)
    {
        foreach (var document in project.Documents)
        {
            var text = (await document.GetTextAsync(cancellation)).ToString();
            if (text.Contains("IIncrementalGenerator", StringComparison.Ordinal) || text.Contains("ISourceGenerator", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>Libraries inside the checkout would otherwise stay locked, which stops the checkout being cleaned or deleted.</summary>
    private static Solution ReadRepositoryLibrariesIntoMemory(Solution solution, string repositoryRoot, HashSet<string> externalInputs)
    {
        var images = new Dictionary<string, AssemblyMetadata>(Paths.Comparer);
        foreach (var projectId in solution.ProjectIds)
        {
            var references = solution.GetProject(projectId)!.MetadataReferences;
            var replaced = references.Select(Replace).ToList();
            if (!replaced.SequenceEqual(references))
                solution = solution.WithProjectMetadataReferences(projectId, replaced);
        }
        return solution;

        MetadataReference Replace(MetadataReference reference)
        {
            if (reference is not PortableExecutableReference { FilePath: { } path } || !Paths.IsUnder(path, repositoryRoot))
                return reference;
            externalInputs.Add(path);
            if (!File.Exists(path))
                return reference;
            if (!images.TryGetValue(path, out var metadata))
                images[path] = metadata = AssemblyMetadata.CreateFromImage(File.ReadAllBytes(path));
            return metadata.GetReference(filePath: path, aliases: reference.Properties.Aliases, embedInteropTypes: reference.Properties.EmbedInteropTypes);
        }
    }
}
