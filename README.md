# csq

`csq` finds and reads C# code by symbol. It asks the compiler (Roslyn) instead of searching text, so it finds calls made through interfaces and tells overloads apart. Its output is kept short because its users are coding agents.

| Command | Answers |
| --- | --- |
| `csq refs <symbol>` | Who uses this? File, line, enclosing member and source of every use |
| `csq impls <symbol>` | What implements, overrides or derives from this? Signatures, at any depth |
| `csq show <symbol>...` | What does this say? The source of each declaration, without reading the whole file |
| `csq outline <file.cs\|type>...` | What is in here? Signatures with line numbers, no bodies |
| `csq status` | Which background processes are running? |
| `csq stop [--all]` | Stops this solution's background process, or all of them. `--solution` takes another solution or a folder, even a deleted one |

```text
$ csq refs Square.Describe
Square.Describe()  2 uses
App/Checkout.cs
 31 Checkout.Describe: shape.Describe() + circle.Describe() + square.Describe(); [via Shape] [x2]

$ csq impls IDiscount.Apply
IDiscount.Apply(int)  2 implementations
Core/Pricing.cs
 10 HalfOff: public int Apply(int price)
 17 TenOff: public int Apply(int price)

$ csq show Order.Validate
Order.Validate()  Core/Order.Validation.cs:5-9
    private void Validate()
    {
        if (Total < 0)
            Submit();
    }

$ csq outline Order.Validation.cs
Core/Order.Validation.cs
 1 namespace Shop.Core
 3-12 public partial class Order
  5-9 private void Validate()
  11 public int this[int line] { get; }
 14-17 public record Line(int Quantity)
  16 public override string ToString()
```

Run `csq --help` for the options, how to name a symbol, and what `csq` can't see.

## Install

Needs the [.NET SDK](https://dotnet.microsoft.com/download) that your solution builds with, because `csq` uses it to load the solution.

1. Download the archive for your system from the [latest release](https://github.com/niall-oss/csq/releases/latest): `csq-win-x64.zip` or `csq-linux-x64.tar.gz`.
2. Unpack it and add the `csq` folder to your `PATH`. Keep the `BuildHost` folders next to the executable: it can't load a solution without them.
3. Tell your agent about it, for example in `CLAUDE.md` or `AGENTS.md`:

```markdown
For C# code, use `csq` instead of grep to find and read symbols:
- `csq refs <symbol>`: who uses it
- `csq impls <symbol>`: what implements, overrides or derives from it
- `csq show <symbol>`: its source
- `csq outline <file.cs|type>`: what is in it

Run `csq --help` for the options and what it can't see.
```

The executables aren't signed, so Windows may warn the first time you run `csq.exe`.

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

To release, run the Release workflow from the Actions tab and choose whether to raise the `patch`, `minor` or `major` part of the latest released version, or use:

```text
gh workflow run release.yml --ref main -f bump=minor
```

It builds both archives, runs a query with each, and creates the tag and the release only if both work. It doesn't run the tests: CI runs those on pull requests only.
