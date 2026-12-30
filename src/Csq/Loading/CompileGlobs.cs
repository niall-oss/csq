using System.Xml;
using System.Xml.Linq;

namespace Csq.Loading;

/// <summary>
/// Whether a new .cs file belongs to the project whose folder it is in. That holds for the SDK's default file
/// patterns; anything that changes them needs MSBuild to decide, which means a full reload.
/// </summary>
internal sealed class CompileGlobs
{
    private static readonly string[] PatternProperties =
        ["EnableDefaultItems", "EnableDefaultCompileItems", "DefaultItemExcludes", "DefaultItemExcludesInProjectFolder"];

    private readonly HashSet<string> namedFiles = new(StringComparer.OrdinalIgnoreCase);
    private bool changesPatterns;

    public static CompileGlobs Read(IEnumerable<string> buildInputs)
    {
        var globs = new CompileGlobs();
        foreach (var path in buildInputs.Where(p => Path.GetExtension(p).ToLowerInvariant() is ".csproj" or ".props" or ".targets" or ".projitems"))
            globs.ReadFile(path);
        return globs;
    }

    public bool DefaultsDecide(string newFile) => !changesPatterns && !namedFiles.Contains(Path.GetFileName(newFile));

    private void ReadFile(string path)
    {
        XDocument document;
        try
        {
            document = XDocument.Load(path);
        }
        catch (Exception e) when (e is XmlException or IOException)
        {
            changesPatterns = true;
            return;
        }

        foreach (var element in document.Descendants())
        {
            if (PatternProperties.Contains(element.Name.LocalName, StringComparer.OrdinalIgnoreCase))
                changesPatterns = true;
            else if (element.Name.LocalName == "Compile")
                ReadCompileItem(element);
        }
    }

    private void ReadCompileItem(XElement item)
    {
        if (item.Attribute("Remove") is not null)
            changesPatterns = true;
        if (item.Attribute("Include")?.Value is not { } include)
            return;
        foreach (var file in include.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (file.AsSpan().ContainsAny("*?$@%"))
                changesPatterns = true;
            else
                namedFiles.Add(file[(file.LastIndexOfAny(['/', '\\']) + 1)..]);
        }
    }
}
