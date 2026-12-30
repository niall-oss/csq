namespace Csq.Tests;

public sealed class FreshnessTests : IDisposable
{
    private readonly TestSolution solution = new();

    public void Dispose() => solution.Dispose();

    [Fact]
    public async Task SourceChanges_ShowInTheNextQueryWithoutReloading()
    {
        Assert.StartsWith("Order.Submit()  2 uses\n", await solution.RefsAsync("Order.Submit"));

        solution.Replace("App/Checkout.cs", "order.Submit();", "order.Submit(); order.Submit();");
        Assert.StartsWith("Order.Submit()  3 uses\n", await solution.RefsAsync("Order.Submit"));

        solution.Write("App/New/Extra.cs", "class Extra { void Go(Shop.Core.Order o) => o.Submit(); }");
        var withNewFile = await solution.RefsAsync("Order.Submit");
        Assert.StartsWith("Order.Submit()  4 uses\n", withNewFile);
        Assert.Contains("App/New/Extra.cs\n 1 Extra.Go: ", withNewFile);

        File.Delete(solution.PathOf("App/New/Extra.cs"));
        Assert.StartsWith("Order.Submit()  3 uses\n", await solution.RefsAsync("Order.Submit"));

        File.Move(solution.PathOf("Core/Order.Validation.cs"), solution.PathOf("Core/Renamed.cs"));
        Assert.Contains("Core/Renamed.cs\n", await solution.RefsAsync("Order.Submit"));

        Assert.Equal(1, solution.LoadCount);
    }

    [Fact]
    public async Task ProjectChanges_Reload()
    {
        solution.Write("App/Skipped.cs", "class Skipped { void Go(Shop.Core.Order o) => o.Submit(); }");
        Assert.StartsWith("Order.Submit()  3 uses\n", await solution.RefsAsync("Order.Submit"));

        solution.Replace("App/App.csproj", "</Project>", """<ItemGroup><Compile Remove="Skipped*.cs" /></ItemGroup></Project>""");
        Assert.StartsWith("Order.Submit()  2 uses\n", await solution.RefsAsync("Order.Submit"));
        Assert.Equal(2, solution.LoadCount);

        solution.Write("App/SkippedToo.cs", "class SkippedToo { void Go(Shop.Core.Order o) => o.Submit(); }");
        Assert.StartsWith("Order.Submit()  2 uses\n", await solution.RefsAsync("Order.Submit"));

        solution.Write("Directory.Build.props", "<Project><PropertyGroup><DefineConstants>$(DefineConstants);X</DefineConstants></PropertyGroup></Project>");
        await solution.RefsAsync("Order.Submit");
        Assert.Equal(4, solution.LoadCount);
    }

    [Fact]
    public async Task CompileErrors_WarnUntilFixed()
    {
        solution.Replace("App/Checkout.cs", "order.Submit();", "order.Submit(); missing.Call();");
        var broken = await solution.RefsAsync("Order.Submit");
        Assert.StartsWith("warning: compile errors, so results may be missing: App (1); first: App/Checkout.cs:23 CS0103 ", broken);
        Assert.Contains("\nOrder.Submit()  2 uses\n", broken);

        solution.Replace("App/Checkout.cs", " missing.Call();", "");
        Assert.StartsWith("Order.Submit()  2 uses\n", await solution.RefsAsync("Order.Submit"));
    }

    [Fact]
    public async Task BreakingADeclaration_WarnsAboutDependentProjects()
    {
        await solution.RefsAsync("Order.Submit");
        solution.Replace("Core/Pricing.cs", "class TenOff", "class ElevenOff");
        Assert.StartsWith("warning: compile errors, so results may be missing: App (1); ", await solution.RefsAsync("Order.Submit"));
    }
}
