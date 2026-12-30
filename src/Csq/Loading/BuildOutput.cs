using Microsoft.CodeAnalysis;

namespace Csq.Loading;

internal static class BuildOutput
{
    /// <summary>Whether the build wrote this file, such as an AssemblyInfo.cs in the project's intermediate folder.</summary>
    public static bool Holds(Document document) =>
        document.FilePath is { } path
        && document.Project.CompilationOutputInfo.AssemblyPath is { } assembly
        && Paths.IsUnder(path, Path.GetDirectoryName(assembly)!);
}
