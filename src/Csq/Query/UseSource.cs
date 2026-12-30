using System.Text.RegularExpressions;

namespace Csq.Query;

internal static partial class UseSource
{
    private const int MaxLength = 100;
    private const int ContextBefore = 40;

    /// <summary>Trims a source line to a size worth printing, keeping the part that holds the use.</summary>
    public static string Shorten(string line, int column)
    {
        var indent = line.Length - line.TrimStart().Length;
        var text = line.Trim();
        var use = Math.Max(0, column - indent);

        var start = text.Length <= MaxLength || use < MaxLength - ContextBefore ? 0 : use - ContextBefore;
        var length = Math.Min(MaxLength, text.Length - start);
        var shown = Whitespace().Replace(text.Substring(start, length), " ");
        return (start > 0 ? "…" : "") + shown + (start + length < text.Length ? "…" : "");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
