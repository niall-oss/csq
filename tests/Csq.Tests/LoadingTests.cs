namespace Csq.Tests;

public sealed class LoadingTests : IDisposable
{
    private readonly TestSolution solution = new();

    public void Dispose() => solution.Dispose();

    [Fact]
    public async Task UnrestoredSolution_IsRestoredOnceAndSaysSo()
    {
        Assert.StartsWith("Order.Submit()  2 uses\n", await solution.RefsAsync("Order.Submit"));
        Assert.Equal(["csq: restoring packages first, so this query is slower"], solution.Progress);

        await solution.RefsAsync("Order.Submit");
        Assert.Single(solution.Progress);
    }

    [Fact]
    public async Task FailingRestore_StopsWithItsError_AndRecovers()
    {
        solution.Write("nuget.config", """<configuration><packageSources><clear /><add key="empty" value="./empty" /></packageSources></configuration>""");
        Directory.CreateDirectory(solution.PathOf("empty"));
        var original = File.ReadAllText(solution.PathOf("App/App.csproj"));
        solution.Replace("App/App.csproj", "</Project>", """<ItemGroup><PackageReference Include="No.Such.Package" Version="1.0.0" /></ItemGroup></Project>""");

        var error = await solution.RefsErrorAsync("Order.Submit");
        Assert.StartsWith("error: dotnet restore failed, so nothing was searched:\n", error);
        Assert.Contains("No.Such.Package", error);

        File.Delete(solution.PathOf("nuget.config"));
        File.WriteAllText(solution.PathOf("App/App.csproj"), original);
        Assert.StartsWith("Order.Submit()  2 uses\n", await solution.RefsAsync("Order.Submit"));
    }

    [Fact]
    public async Task BrokenProject_IsNamedInTheAnswer()
    {
        await solution.RefsAsync("Order.Submit");
        solution.Replace("App/App.csproj", "</Project>", "<Broken>");
        // Restored output that looks current, so the load itself has to report the project.
        foreach (var assets in Directory.EnumerateFiles(solution.Directory, "project.assets.json", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(assets, DateTime.UtcNow.AddMinutes(1));

        var output = await solution.RefsAsync("Order.Submit");
        Assert.StartsWith("warning: App/App.csproj failed to load, so its uses may be missing: ", output);
        Assert.Contains("To fix, run: dotnet build App/App.csproj\n", output);
        Assert.Contains("\nOrder.Submit()  1 use\n", output);
    }

    [Fact]
    public async Task UnbuiltGenerator_WarnsInsteadOfFailing()
    {
        solution.Replace("App/App.csproj", "</Project>", """<ItemGroup><Analyzer Include="../Gen/bin/Gen.dll" /></ItemGroup></Project>""");
        var output = await solution.RefsAsync("Order.Submit");
        Assert.StartsWith("warning: source generator Gen.dll isn't built, so uses may be missing.", output);
        Assert.Contains("\nOrder.Submit()  2 uses\n", output);
    }

    [Fact]
    public async Task SeveralSolutions_AreNamedInTheAnswer()
    {
        solution.Write("App/Small.slnx", "<Solution />");
        Assert.StartsWith("Order.Submit()  2 uses in Shop.slnx\n", await solution.RefsAsync("Order.Submit"));
    }
}
