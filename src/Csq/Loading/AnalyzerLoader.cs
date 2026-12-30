using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;

namespace Csq.Loading;

/// <summary>
/// Loads source generators. Those built inside the repository are read into memory, because loading them from
/// disk locks the file on Windows and the next build in that checkout would fail.
/// </summary>
internal sealed class AnalyzerLoader(string repositoryRoot) : IAnalyzerAssemblyLoader
{
    private static readonly ConcurrentDictionary<string, DirectoryContext> PackageContexts = new(Paths.Comparer);

    private readonly ConcurrentDictionary<string, DirectoryContext> repositoryContexts = new(Paths.Comparer);

    public void AddDependencyLocation(string fullPath)
    {
    }

    public Assembly LoadFromPath(string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath)!;
        var context = Paths.IsUnder(fullPath, repositoryRoot)
            ? repositoryContexts.GetOrAdd(directory, d => new DirectoryContext(d, inMemory: true))
            : PackageContexts.GetOrAdd(directory, d => new DirectoryContext(d, inMemory: false));
        return context.LoadFile(fullPath);
    }

    private sealed class DirectoryContext(string directory, bool inMemory)
        : AssemblyLoadContext(directory, isCollectible: inMemory)
    {
        private static readonly HashSet<string> RoslynAssemblies =
        [
            "Microsoft.CodeAnalysis",
            "Microsoft.CodeAnalysis.CSharp",
            "Microsoft.CodeAnalysis.Workspaces",
            "Microsoft.CodeAnalysis.CSharp.Workspaces",
        ];

        private readonly ConcurrentDictionary<string, Lazy<Assembly>> loaded = new(Paths.Comparer);

        public Assembly LoadFile(string path) => loaded.GetOrAdd(path, p => new Lazy<Assembly>(() => Read(p))).Value;

        protected override Assembly? Load(AssemblyName name)
        {
            // Types passed between Roslyn and a generator must come from the copy that Roslyn itself uses.
            if (name.Name is null || IsSharedWithHost(name.Name))
                return null;
            var path = Path.Combine(Name!, name.Name + ".dll");
            return File.Exists(path) ? LoadFile(path) : null;
        }

        private static bool IsSharedWithHost(string name) =>
            RoslynAssemblies.Contains(name) || name == "netstandard" || name.StartsWith("System.", StringComparison.Ordinal);

        private Assembly Read(string path)
        {
            if (!IsCollectible)
                return LoadFromAssemblyPath(path);
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            return LoadFromStream(stream);
        }
    }
}
