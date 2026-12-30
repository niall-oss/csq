using System.Text;

namespace Csq.Query;

internal sealed record QuerySegment(string Name, int? Arity);

/// <summary>A symbol as typed: <c>Method</c>, <c>Type.Method(int)</c>, <c>Ns.Type&lt;T&gt;.this[int]</c> and so on.</summary>
internal sealed record SymbolQuery(IReadOnlyList<QuerySegment> Segments, IReadOnlyList<string>? Parameters)
{
    public QuerySegment Last => Segments[^1];

    public static SymbolQuery Parse(string text)
    {
        var name = text.Trim();
        if (name.StartsWith("global::", StringComparison.Ordinal))
            name = name["global::".Length..];

        List<string>? parameters = null;
        if (name.IndexOfAny(['(', '[']) is var open and >= 0)
        {
            if (name[^1] != (name[open] == '(' ? ')' : ']'))
                throw Invalid(text);
            parameters = SplitTopLevel(name[(open + 1)..^1], ',').Where(p => p.Length > 0).ToList();
            name = name[..open];
        }

        var segments = SplitTopLevel(name, '.').Select(ParseSegment).ToList();
        if (segments.Any(s => s.Name.Length == 0))
            throw Invalid(text);
        return new SymbolQuery(segments, parameters);
    }

    /// <summary>Splits on a separator that isn't inside brackets, such as the comma in <c>Dictionary&lt;int, string&gt;</c>.</summary>
    private static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        var depth = 0;
        foreach (var c in text)
        {
            if (c is '<' or '(' or '[')
                depth++;
            else if (c is '>' or ')' or ']')
                depth--;

            if (c == separator && depth == 0)
            {
                parts.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        parts.Add(current.ToString().Trim());
        return parts;
    }

    private static QuerySegment ParseSegment(string text)
    {
        var generic = text.IndexOf('<');
        return generic < 0
            ? new QuerySegment(text, null)
            : new QuerySegment(text[..generic], SplitTopLevel(text[(generic + 1)..].TrimEnd('>'), ',').Count);
    }

    private static CsqException Invalid(string text) =>
        new($"error: '{text}' isn't a symbol; use Method, Type.Method, 'Type.Method(int)' or the fully qualified name");
}
