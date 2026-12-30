using System.Reflection;

namespace Csq.Background;

internal static class ProductVersion
{
    public static string Number { get; } =
        typeof(ProductVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>Includes the build, so a process left over from an earlier build of the same version is replaced too.</summary>
    public static string Current { get; } = $"{Number}+{typeof(ProductVersion).Assembly.ManifestModule.ModuleVersionId:N}";
}
