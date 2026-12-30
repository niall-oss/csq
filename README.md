# csq

`csq` answers "who uses this?" about a C# solution. It asks the compiler (Roslyn) instead of searching text, so it finds calls made through interfaces and tells overloads apart. Its output is kept short because its users are coding agents.

```text
$ csq refs Square.Describe
Square.Describe()  2 uses
App/Checkout.cs
 31 Checkout.Describe: shape.Describe() + circle.Describe() + square.Describe(); [via Shape] [x2]
```

Run `csq --help` for the commands, how to name a symbol, and what `csq` can't see.

## Background process

Loading a solution is slow, so the first query starts a process that keeps it loaded. Each later query first checks the files on disk and applies what changed. There is one process per solution path, so each git worktree has its own.

| Variable | Default | Meaning |
| --- | --- | --- |
| `CSQ_IDLE_MINUTES` | 120 | A process exits after this long without a query |
| `CSQ_MAX_PROCESSES` | 3 | Starting one more stops the least recently used |
| `CSQ_HOME` | `~/.csq` | Where processes register and write error logs |

Run `csq stop --all` before updating or rebuilding `csq`: on Windows a running process locks its own files.

If packages aren't restored, `csq` runs `dotnet restore` first.

## Development

Needs the .NET 11 SDK.

```text
dotnet build
dotnet test
```

The tests copy the solution in `tests/Csq.Tests/Fixture` to a temporary folder and query it there.
