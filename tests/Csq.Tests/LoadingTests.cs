namespace Csq.Tests;

public sealed class LoadingTests
{
    [Fact]
    public async Task UnrestoredSolution_IsRestoredOnceAndSaysSo()
    {
        using var solution = TestSolution.Unrestored();
        Assert.StartsWith("Order.Submit()  2 uses\n", await solution.RefsAsync("Order.Submit"));
        Assert.Equal(["csq: restoring packages first, so this query is slower"], solution.Progress);

        await solution.RefsAsync("Order.Submit");
        Assert.Single(solution.Progress);
    }

    [Fact]
    public async Task FailingRestore_StopsWithItsError_AndRecovers()
    {
        using var solution = TestSolution.Unrestored();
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
        using var solution = new TestSolution();
        solution.Replace("App/App.csproj", "</Project>", "<Broken>");
        solution.MarkRestored();

        var output = await solution.RefsAsync("Order.Submit");
        Assert.StartsWith("warning: App/App.csproj failed to load, so its results may be missing: ", output);
        Assert.Contains("To fix, run: dotnet build App/App.csproj\n", output);
        Assert.Contains("\nOrder.Submit()  1 use\n", output);
    }

    [Fact]
    public async Task UnbuiltGenerator_WarnsInsteadOfFailing()
    {
        using var solution = new TestSolution();
        solution.Replace("App/App.csproj", "</Project>", """<ItemGroup><Analyzer Include="../Gen/bin/Gen.dll" /></ItemGroup></Project>""");
        solution.MarkRestored();
        var output = await solution.RefsAsync("Order.Submit");
        Assert.StartsWith("warning: source generator Gen.dll isn't built, so results may be missing.", output);
        Assert.Contains("\nOrder.Submit()  2 uses\n", output);
    }
}
