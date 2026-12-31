using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Csq.Loading;

/// <param name="OthersInRepository">The repository holds more solutions than this one, so answers should name it.</param>
internal sealed record CurrentSolution(Solution Solution, string SolutionPath, IReadOnlyList<string> Warnings, bool OthersInRepository)
{
    public string Directory { get; } = Path.GetDirectoryName(SolutionPath)!;
}

/// <summary>Keeps one solution loaded, and brings it up to date with the disk each time it is asked for.</summary>
internal sealed class SolutionHost(string solutionPath)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string repositoryRoot = Paths.FindGitRoot(Path.GetDirectoryName(solutionPath)!) ?? Path.GetDirectoryName(solutionPath)!;
    private LoadedState? state;

    public int LoadCount { get; private set; }

    public bool IsLoaded => state is not null;

    public async Task<CurrentSolution> GetCurrentAsync(Action<string> progress, CancellationToken cancellation)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            if (!File.Exists(solutionPath))
                throw new CsqException($"error: {solutionPath} no longer exists");

            if (state is null || !await TryRefreshAsync(state, cancellation))
            {
                state = null;
                state = await LoadAsync(progress, cancellation);
            }
            return state.Current;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<LoadedState> LoadAsync(Action<string> progress, CancellationToken cancellation)
    {
        // Everything here is recorded before loading, so a change made during the load shows up as one afterwards.
        var solutionStamp = FileStamp.Of(solutionPath);
        var projectPaths = await SolutionLoader.ReadProjectPathsAsync(solutionPath, cancellation);
        var roots = ScanRoots(projectPaths);
        var scan = DiskScanner.Scan(roots);

        await PackageRestorer.RestoreIfNeededAsync(solutionPath, repositoryRoot, projectPaths, scan, progress, cancellation);
        var assets = StampAll(projectPaths.Select(p => PackageRestorer.AssetsFileOf(p, repositoryRoot)));
        var loaded = await SolutionLoader.LoadAsync(solutionPath, projectPaths, repositoryRoot, cancellation);
        LoadCount++;

        var externalInputs = StampAll(loaded.ExternalInputs);
        foreach (var (path, stamp) in assets)
            externalInputs[path] = stamp;

        return new LoadedState
        {
            Current = new CurrentSolution(loaded.Solution, solutionPath, loaded.Warnings, SolutionLocator.HasSeveral(repositoryRoot)),
            SolutionStamp = solutionStamp,
            Roots = roots,
            Scan = scan,
            Globs = CompileGlobs.Read(scan.BuildInputs.Keys),
            ExternalInputs = externalInputs,
            Documents = StampAll(loaded.Solution.Projects
                .SelectMany(p => p.Documents.Concat<TextDocument>(p.AdditionalDocuments))
                .Select(d => d.FilePath)
                .OfType<string>()),
        };
    }

    private List<string> ScanRoots(IReadOnlyList<string> projectPaths) =>
        projectPaths
            .Select(p => Path.GetDirectoryName(p)!)
            .Where(d => !Paths.IsUnder(d, repositoryRoot) && !Paths.Comparer.Equals(d, repositoryRoot) && Directory.Exists(d))
            .Distinct(Paths.Comparer)
            .Prepend(repositoryRoot)
            .ToList();

    private static Dictionary<string, FileStamp?> StampAll(IEnumerable<string> paths)
    {
        var stamps = new Dictionary<string, FileStamp?>(Paths.Comparer);
        foreach (var path in paths)
            stamps.TryAdd(path, FileStamp.Of(path));
        return stamps;
    }

    /// <returns>False when only a full reload can bring the solution up to date.</returns>
    private async Task<bool> TryRefreshAsync(LoadedState loaded, CancellationToken cancellation)
    {
        var scan = DiskScanner.Scan(loaded.Roots.Where(Directory.Exists));
        if (NeedsReload(loaded, scan))
            return false;

        // Applied to copies and stored only at the end, so a failure part-way can't mark a stale file as current.
        var solution = loaded.Current.Solution;
        var stamps = new Dictionary<string, FileStamp?>(loaded.Documents, Paths.Comparer);
        var added = scan.Sources.Where(f => !loaded.Scan.Sources.Contains(f) && !loaded.Documents.ContainsKey(f)).ToList();
        foreach (var path in added)
        {
            if (!loaded.Globs.DefaultsDecide(path) || ProjectsOwning(path, solution) is not { } owners)
                return false;
            var stamp = FileStamp.Of(path);
            if (await ReadAsync(path, cancellation) is not { } text)
            {
                scan.Sources.Remove(path);
                continue;
            }
            foreach (var project in owners)
                solution = solution.AddDocument(DocumentId.CreateNewId(project), Path.GetFileName(path), text, filePath: path);
            stamps[path] = stamp;
        }

        foreach (var (path, knownStamp) in stamps.ToList())
        {
            var stamp = FileStamp.Of(path);
            if (stamp == knownStamp)
                continue;
            var documents = solution.GetDocumentIdsWithFilePath(path);

            if (stamp is null || await ReadAsync(path, cancellation) is not { } text)
            {
                // `dotnet clean` deletes these, but the compiler would write the same ones again.
                if (documents.Any(id => solution.GetDocument(id) is { } document && BuildOutput.Holds(document)))
                    continue;
                if (!documents.All(solution.ContainsDocument))
                    return false;
                solution = solution.RemoveDocuments(documents);
                stamps.Remove(path);
                continue;
            }

            foreach (var id in documents)
            {
                solution = solution.GetDocument(id) is { } document
                    ? solution.WithDocumentText(id, document.TryGetText(out var known) ? AsEditOf(known, text) : text)
                    : solution.WithAdditionalDocumentText(id, text);
            }
            stamps[path] = stamp;
        }

        loaded.Documents = stamps;
        loaded.Scan = scan;
        loaded.Current = loaded.Current with { Solution = solution };
        return true;
    }

    private bool NeedsReload(LoadedState loaded, DiskScan scan) =>
        FileStamp.Of(solutionPath) != loaded.SolutionStamp
        || !SameStamps(scan.BuildInputs, loaded.Scan.BuildInputs)
        || !scan.Markup.SetEquals(loaded.Scan.Markup)
        || loaded.ExternalInputs.Any(input => FileStamp.Of(input.Key) != input.Value);

    private static bool SameStamps(Dictionary<string, FileStamp> left, Dictionary<string, FileStamp> right) =>
        left.Count == right.Count && left.All(l => right.TryGetValue(l.Key, out var stamp) && stamp == l.Value);

    /// <returns>
    /// The project whose folder holds the file, once per target framework; empty when none does; null when project
    /// folders are nested, so that MSBuild has to decide.
    /// </returns>
    private static List<ProjectId>? ProjectsOwning(string path, Solution solution)
    {
        var owners = solution.Projects
            .Where(p => p.FilePath is not null && Paths.IsUnder(path, Path.GetDirectoryName(p.FilePath)!))
            .GroupBy(p => p.FilePath!, Paths.Comparer)
            .ToList();
        return owners.Count switch
        {
            0 => [],
            1 => owners[0].Select(p => p.Id).ToList(),
            _ => null,
        };
    }

    /// <returns>Null when the file was deleted before it could be read.</returns>
    private static async Task<SourceText?> ReadAsync(string path, CancellationToken cancellation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return SourceText.From(stream, Encoding.UTF8);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5)
                    throw new CsqException($"error: can't read {path}, so the answer would be out of date: {e.Message}");
                await Task.Delay(50 * attempt, cancellation);
            }
        }
    }

    /// <summary>
    /// The current text as a change to the known one. Given an unrelated text, Roslyn assumes that every declaration
    /// in the file changed, and then all dependent projects are checked for errors again.
    /// </summary>
    private static SourceText AsEditOf(SourceText known, SourceText current)
    {
        var shorter = Math.Min(known.Length, current.Length);
        var before = 0;
        while (before < shorter && known[before] == current[before])
            before++;
        var after = 0;
        while (after < shorter - before && known[known.Length - 1 - after] == current[current.Length - 1 - after])
            after++;

        var replacement = current.ToString(TextSpan.FromBounds(before, current.Length - after));
        return known.WithChanges(new TextChange(TextSpan.FromBounds(before, known.Length - after), replacement));
    }

    private sealed class LoadedState
    {
        public required CurrentSolution Current { get; set; }
        public required DiskScan Scan { get; set; }
        public required FileStamp? SolutionStamp { get; init; }
        public required IReadOnlyList<string> Roots { get; init; }
        public required CompileGlobs Globs { get; init; }
        public required Dictionary<string, FileStamp?> ExternalInputs { get; init; }
        public required Dictionary<string, FileStamp?> Documents { get; set; }
    }
}
