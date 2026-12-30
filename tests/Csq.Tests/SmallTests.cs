using Csq.Loading;
using Csq.Query;

namespace Csq.Tests;

public sealed class SmallTests
{
    [Fact]
    public void Query_ParsesGenericsAndParameters()
    {
        var query = SymbolQuery.Parse("global::A.B<T, U>.Get<X>(Dictionary<int, string>, int[])");
        Assert.Equal([new("A", null), new("B", 2), new("Get", 1)], query.Segments);
        Assert.Equal(["Dictionary<int, string>", "int[]"], query.Parameters!);
    }

    [Fact]
    public void LongLine_KeepsThePartWithTheUse()
    {
        var line = "    " + new string('a', 150) + " Target() " + new string('b', 150);
        var shown = UseSource.Shorten(line, line.IndexOf("Target", StringComparison.Ordinal));
        Assert.Contains("Target()", shown);
        Assert.Equal(102, shown.Length);
    }

    [Fact]
    public void Solution_IsTheOutermostInTheRepository()
    {
        var root = Directory.CreateTempSubdirectory("csq-locate").FullName;
        try
        {
            var inner = Directory.CreateDirectory(Path.Combine(root, "game", "scripts")).FullName;
            Directory.CreateDirectory(Path.Combine(root, ".git"));
            File.WriteAllText(Path.Combine(root, "game", "Game.sln"), "");
            Assert.EndsWith("Game.sln", SolutionLocator.Locate(inner, null));
            Assert.False(SolutionLocator.HasSeveral(root));

            File.WriteAllText(Path.Combine(root, "All.sln"), "");
            Assert.EndsWith("All.sln", SolutionLocator.Locate(inner, null));
            Assert.True(SolutionLocator.HasSeveral(root));

            File.WriteAllText(Path.Combine(root, "Other.slnx"), "");
            var error = Assert.Throws<CsqException>(() => SolutionLocator.Locate(root, null)).Message;
            Assert.EndsWith("\n All.sln\n Other.slnx", error);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
