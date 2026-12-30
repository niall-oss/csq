using Csq.Query;

namespace Csq.Tests;

[Collection(SharedSolution.Name)]
public sealed class RefsTests(TestSolution solution)
{
    private async Task AssertRefsAsync(string symbol, string expected, RefsOptions? options = null) =>
        Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", await solution.RefsAsync(symbol, options));

    [Fact]
    public Task Implementation_IncludesInterfaceCallsDelegateAndNameof_ButNoSibling() => AssertRefsAsync("HalfOff.Apply(int)", """
        HalfOff.Apply(int)  5 uses
        App/Checkout.cs
         8 Checkout._discount: private readonly Func<int, int> _discount = new HalfOff().Apply;
         10 Checkout.ThroughInterface: public int ThroughInterface(IDiscount discount) => discount.Apply(100); [via IDiscount]
         12 Checkout.Direct: public int Direct(HalfOff half, TenOff ten) => half.Apply(1) + ten.Apply(2);
         16 Checkout.Name: public string Name() => nameof(HalfOff.Apply);
        Core/Pricing.cs
         12 HalfOff.Apply: public int Apply(int price, string code) => code == "" ? price : Apply(price);
        """);

    [Fact]
    public Task Overload_ListsOnlyItsOwnCalls() => AssertRefsAsync("HalfOff.Apply(int, string)", """
        HalfOff.Apply(int, string)  2 uses
        App/Checkout.cs
         14 Checkout.WithCode: public int WithCode(HalfOff half) => half.Apply(1, "x");
         16 Checkout.Name: public string Name() => nameof(HalfOff.Apply);
        """);

    [Fact]
    public Task InterfaceMember_LeavesOutCallsOnImplementations() => AssertRefsAsync("IDiscount.Apply", """
        IDiscount.Apply(int)  1 use
        App/Checkout.cs
         10 Checkout.ThroughInterface: public int ThroughInterface(IDiscount discount) => discount.Apply(100);
        """);

    [Fact]
    public Task Override_IncludesBaseCallsThatCanReachIt() => AssertRefsAsync("Square.Describe", """
        Square.Describe()  2 uses
        App/Checkout.cs
         31 Checkout.Describe: shape.Describe() + circle.Describe() + square.Describe(); [via Shape] [x2]
        """);

    [Fact]
    public Task BaseMember_IncludesBaseCall() => AssertRefsAsync("Shape.Describe", """
        Shape.Describe()  2 uses
        App/Checkout.cs
         31 Checkout.Describe: shape.Describe() + circle.Describe() + square.Describe();
        Core/Pricing.cs
         27 Circle.Describe: public override string Describe() => "circle, " + base.Describe();
        """);

    [Fact]
    public Task PartialClass_FindsUsesInEveryPart_AndCountsDocComments() => AssertRefsAsync("Order.Submit", """
        Order.Submit()  2 uses
        App/Checkout.cs
         23 Checkout.Pay: order.Submit();
        Core/Order.Validation.cs
         8 Order.Validate: Submit();
        not listed: 1 in doc comments (--docs)
        """);

    [Fact]
    public Task Property_MarksWrites() => AssertRefsAsync("Order.Total", """
        Order.Total  5 uses
        App/Checkout.cs
         20 Checkout.Pay: order.Total = 5; [write]
         21 Checkout.Pay: order.Total += order.Total; [write] [x2]
        Core/Order.Validation.cs
         7 Order.Validate: if (Total < 0)
        Core/Order.cs
         10 Order.Order: public Order(int total) => Total = total; [write]
        """);

    [Fact]
    public Task Field_MarksCompoundAssignment() => AssertRefsAsync("Order.Note", """
        Order.Note  1 use
        App/Checkout.cs
         22 Checkout.Pay: order.Note ??= ""; [write]
        """);

    [Fact]
    public Task RecordProperty_IncludesNamedArgument() => AssertRefsAsync("Line.Quantity", """
        Line.Quantity  2 uses
        App/Checkout.cs
         24 Checkout.Pay: var line = new Line(Quantity: 2); [write]
         25 Checkout.Pay: Console.WriteLine(order[0] + line.Quantity + Clock.Ticks());
        """);

    [Fact]
    public Task Constructor_IncludesTargetTypedNew() => AssertRefsAsync("Order.Order", """
        Order.Order(int)  1 use
        App/Checkout.cs
         28 Checkout.Create: public Order Create() => new(3);
        """);

    [Fact]
    public Task Indexer_IsFound() => AssertRefsAsync("Order.this[int]", """
        Order.this[int]  1 use
        App/Checkout.cs
         25 Checkout.Pay: Console.WriteLine(order[0] + line.Quantity + Clock.Ticks());
        """);

    [Fact]
    public Task Type_IncludesConstructionAndDeclarations() => AssertRefsAsync("TenOff", """
        TenOff  1 use
        App/Checkout.cs
         12 Checkout.Direct: public int Direct(HalfOff half, TenOff ten) => half.Apply(1) + ten.Apply(2);
        """);

    [Fact]
    public Task MultiTargetedProject_ReportsEachUseOnce() => AssertRefsAsync("Clock.Ticks", """
        Clock.Ticks()  2 uses
        App/Checkout.cs
         25 Checkout.Pay: Console.WriteLine(order[0] + line.Quantity + Clock.Ticks());
        Multi/Clock.cs
         7 Clock.Twice: public static int Twice() => Ticks() * 2;
        """);

    [Fact]
    public Task Unused_SaysZero() => AssertRefsAsync("Shop.App.Checkout.Create()", "Checkout.Create()  0 uses");

    [Fact]
    public Task UnusedOverrideOfALibraryMember_SaysItCanStillBeCalled() => AssertRefsAsync("Line.ToString", """
        Line.ToString()  0 uses
        not unused: library code can call it as Object.ToString
        """);

    [Fact]
    public async Task SeveralSolutionsInTheRepository_AreNamedInTheAnswer() =>
        Assert.StartsWith("Order.Submit()  2 uses in Shop.slnx\n", await solution.RefsAsync("Order.Submit", othersInRepository: true));

    [Fact]
    public async Task GeneratedCode_IsCountedAndListedOnRequest()
    {
        var output = await solution.RefsAsync("Receipt.Number");
        Assert.StartsWith("Receipt.Number  0 uses\nnot listed: ", output);
        Assert.EndsWith(" in generated code (--generated)\n", output);

        var listed = await solution.RefsAsync("Receipt.Number", new RefsOptions("", Generated: true));
        Assert.Contains(".g.cs\n", listed);
        Assert.DoesNotContain("not listed", listed);
    }

    [Fact]
    public async Task AmbiguousName_ListsShortestNamesThatWork()
    {
        var error = await solution.RefsErrorAsync("Apply");
        Assert.Equal("""
            error: 'Apply' matches 4 symbols; name one:
             HalfOff.Apply(int)
             HalfOff.Apply(int, string)
             IDiscount.Apply
             TenOff.Apply
            """.ReplaceLineEndings("\n"), error);
    }

    [Fact]
    public async Task UnknownSymbol_SuggestsSimilarNames()
    {
        Assert.Equal("error: no symbol 'Nothing' is declared in this solution", await solution.RefsErrorAsync("Nothing"));
        Assert.Equal("error: no symbol 'Order.submit' is declared in this solution; similar:\n Order.Submit", await solution.RefsErrorAsync("Order.submit"));
    }

    [Theory]
    [InlineData("Order.")]
    [InlineData("Apply(int")]
    [InlineData("")]
    public async Task MalformedSymbol_IsAUsageError(string symbol) =>
        Assert.Contains("isn't a symbol", await solution.RefsErrorAsync(symbol));
}
