using Csq.Query;

namespace Csq.Tests;

[Collection(SharedSolution.Name)]
public sealed class SourceTests(TestSolution solution)
{
    private static string Lines(string text) => text.ReplaceLineEndings("\n") + "\n";

    private async Task AssertShowsAsync(string symbol, string expected) =>
        Assert.Equal(new Answer(Lines(expected)), await solution.ShowAsync(symbol));

    private async Task AssertOutlinesAsync(string target, string expected) =>
        Assert.Equal(new Answer(Lines(expected)), await solution.OutlineAsync(target));

    [Fact]
    public Task Method_ShowsItsSourceAsWritten() => AssertShowsAsync("Order.Validate", """
        Order.Validate()  Core/Order.Validation.cs:5-9
            private void Validate()
            {
                if (Total < 0)
                    Submit();
            }
        """);

    [Fact]
    public Task PartialType_ShowsEveryPart_WithItsComments() => AssertShowsAsync("Order", """
        Order  Core/Order.Validation.cs:3-12
        public partial class Order
        {
            private void Validate()
            {
                if (Total < 0)
                    Submit();
            }

            public int this[int line] => line;
        }
        Order  Core/Order.cs:3-13
        /// <summary>Raised by <see cref="Submit"/>.</summary>
        public partial class Order
        {
            public int Total { get; set; }

            public string? Note;

            public Order(int total) => Total = total;

            public void Submit() => Validate();
        }
        """);

    [Fact]
    public Task Field_ShowsItsWholeDeclaration() => AssertShowsAsync("Order.Note", """
        Order.Note  Core/Order.cs:8
            public string? Note;
        """);

    [Fact]
    public Task MultiTargetedProject_ShowsADeclarationOnce() => AssertShowsAsync("Clock.Ticks", """
        Clock.Ticks()  Multi/Clock.cs:5
                public static int Ticks() => 1;
        """);

    [Fact]
    public async Task GeneratedParts_AreCounted()
    {
        var shown = await solution.ShowAsync("ReceiptContext");
        Assert.StartsWith("ReceiptContext  App/Json.cs:10-11\n[JsonSerializable(typeof(Receipt))]\n", shown.Text);
        Assert.Matches(@"\nnot shown: \d+ generated parts\n$", shown.Text);
    }

    [Fact]
    public async Task UnresolvedSymbol_LeavesTheOtherAnswers() => Assert.Equal(
        new Answer(Lines("""
            error: no symbol 'Nothing' is declared in this solution

            Order.Note  Core/Order.cs:8
                public string? Note;
            """), ExitCodes.SymbolNotResolved),
        await solution.ShowAsync("Nothing", "Order.Note"));

    [Fact]
    public async Task ImplicitConstructor_SaysItHasNoSource() => Assert.Equal(
        new Answer("error: HalfOff.HalfOff() is implicit, so it has no source\n", ExitCodes.SymbolNotResolved),
        await solution.ShowAsync("HalfOff.HalfOff"));

    [Fact]
    public Task File_OutlinesEveryType() => AssertOutlinesAsync("Order.Validation.cs", """
        Core/Order.Validation.cs
         1 namespace Shop.Core
         3-12 public partial class Order
          5-9 private void Validate()
          11 public int this[int line] { get; }
         14-17 public record Line(int Quantity)
          16 public override string ToString()
        """);

    [Fact]
    public Task Type_OutlinesItsPartsOnly() => AssertOutlinesAsync("Order", """
        Core/Order.Validation.cs
         3-12 public partial class Order
          5-9 private void Validate()
          11 public int this[int line] { get; }
        Core/Order.cs
         4-13 public partial class Order
          6 public int Total { get; set; }
          8 public string? Note
          10 public Order(int total)
          12 public void Submit()
        """);

    [Fact]
    public async Task FileByFullPath_IsFound() =>
        Assert.StartsWith("Core/Pricing.cs\n", (await solution.OutlineAsync(solution.PathOf("Core/Pricing.cs"))).Text);

    [Fact]
    public async Task OutlineOfSomethingElse_SaysWhatToDo()
    {
        Assert.Equal(new Answer("error: no file 'None.cs' in Shop.slnx\n", ExitCodes.SymbolNotResolved), await solution.OutlineAsync("None.cs"));
        Assert.Equal(
            new Answer("error: 'Order.Submit' isn't a type or a .cs file; see its source with csq show\n", ExitCodes.Failed),
            await solution.OutlineAsync("Order.Submit"));
    }
}

public sealed class EditedSourceTests
{
    [Fact]
    public async Task LongType_IsOutlinedUnlessAllIsAsked_AndSharedFileNamesAreListed()
    {
        using var solution = new TestSolution();
        solution.Write("Core/Long.cs", $"class Long\n{{\n    int a;\n{new string('\n', 150)}}}\n");
        solution.Write("App/Order.cs", "");

        Assert.Equal(
            new Answer("Long  154 lines, so only outlined: show its members, or all of it with --all\nCore/Long.cs\n 1-154 class Long\n  3 int a\n"),
            await solution.ShowAsync("Long"));
        Assert.StartsWith("Long  Core/Long.cs:1-154\nclass Long\n", (await solution.ShowAsync(new SourceOptions(["Long"], All: true))).Text);
        Assert.Equal(
            new Answer("error: 'Order.cs' matches 2 files; name one:\n App/Order.cs\n Core/Order.cs\n", ExitCodes.SymbolNotResolved),
            await solution.OutlineAsync("Order.cs"));
    }
}
