using Csq.Query;

namespace Csq;

internal enum Verb
{
    Help,
    Version,
    Refs,
    Status,
    Stop,
    Serve,
}

internal sealed record CommandLine(Verb Verb, RefsOptions? Refs = null, string? Solution = null, bool All = false)
{
    public const string ServeCommand = "__serve";

    public const string Help = """
        csq: finds the uses of a C# symbol with the compiler, not text search.

        csq refs <symbol>     every use: file, line, enclosing member, source
          --all               no cap (default 20 lines)
          --generated         also list uses in generated code
          --docs              also list uses in doc comments
          --project <name>    pick the declaration in this project
          --solution <path>   default: the outermost solution in the git repository
        csq status            list background processes
        csq stop [--all]      stop this solution's background process, or all of them

        <symbol> is Method, Type.Method, 'Type.Method(int)', Type.Type (constructor),
        Type.this (indexer), a type, property, field or event, or the fully qualified name.
        Quote names with parentheses. If several symbols match, csq lists them and exits 1.

        [via X]       called through interface or base type X, so it may reach this member
        [write]       assigns the property or field
        [unresolved]  code doesn't compile here; this is one of several possible meanings

        Not found by csq, so use grep: names in strings, reflection, docs, Godot .tscn scenes and
        signals, and members the runtime calls by itself. Calls made directly on an override or
        implementation aren't uses of the base or interface member.
        """;

    public static CommandLine Parse(string[] args)
    {
        if (args.Length == 0 || args.Any(a => a is "--help" or "-h" or "help"))
            return new CommandLine(Verb.Help);

        var options = new Queue<string>(args.Skip(1));
        return args[0] switch
        {
            "--version" => new CommandLine(Verb.Version),
            "refs" => ParseRefs(options),
            "status" when options.Count == 0 => new CommandLine(Verb.Status),
            "stop" => ParseStop(options),
            ServeCommand when options.Count == 1 => new CommandLine(Verb.Serve, Solution: options.Dequeue()),
            _ => throw Usage($"unknown command '{string.Join(' ', args)}'"),
        };
    }

    private static CommandLine ParseRefs(Queue<string> options)
    {
        var refs = new RefsOptions("");
        string? solution = null;
        while (options.TryDequeue(out var option))
        {
            (refs, solution) = option switch
            {
                "--all" => (refs with { All = true }, solution),
                "--generated" => (refs with { Generated = true }, solution),
                "--docs" => (refs with { Docs = true }, solution),
                "--project" => (refs with { Project = ValueOf(option, options) }, solution),
                "--solution" => (refs, ValueOf(option, options)),
                _ when !option.StartsWith('-') && refs.Symbol == "" => (refs with { Symbol = option }, solution),
                _ => throw Usage($"unexpected '{option}'"),
            };
        }
        return refs.Symbol == "" ? throw Usage("refs needs a symbol") : new CommandLine(Verb.Refs, refs, solution);
    }

    private static CommandLine ParseStop(Queue<string> options)
    {
        var stop = new CommandLine(Verb.Stop);
        while (options.TryDequeue(out var option))
        {
            stop = option switch
            {
                "--all" => stop with { All = true },
                "--solution" => stop with { Solution = ValueOf(option, options) },
                _ => throw Usage($"unexpected '{option}'"),
            };
        }
        return stop;
    }

    private static string ValueOf(string option, Queue<string> options) =>
        options.TryDequeue(out var value) ? value : throw Usage($"{option} needs a value");

    private static CsqException Usage(string problem) => new($"error: {problem}; see csq --help");
}
