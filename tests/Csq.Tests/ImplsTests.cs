using Csq.Query;

namespace Csq.Tests;

[Collection(SharedSolution.Name)]
public sealed class ImplsTests(TestSolution solution)
{
    private async Task AssertImplsAsync(string symbol, string expected) =>
        Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", await solution.ImplsAsync(symbol));

    [Fact]
    public Task InterfaceMember_ListsItsImplementations_ButNoOverload() => AssertImplsAsync("IDiscount.Apply", """
        IDiscount.Apply(int)  2 implementations
        Core/Pricing.cs
         10 HalfOff: public int Apply(int price)
         17 TenOff: public int Apply(int price)
        """);

    [Fact]
    public Task Class_ListsDerivedClasses() => AssertImplsAsync("Shape", """
        Shape  2 implementations
        Core/Pricing.cs
         25-28 public class Circle : Shape
         30-33 public class Square : Shape
        """);

    [Fact]
    public Task OverridableMember_WithoutOverrides_SaysZero() => AssertImplsAsync("Circle.Describe", "Circle.Describe()  0 implementations");

    [Theory]
    [InlineData("Order.Submit", "Order.Submit()")]
    [InlineData("Order.Note", "Order.Note")]
    [InlineData("Order.Order", "Order.Order(int)")]
    [InlineData("Clock", "Clock")]
    public async Task SymbolNothingCanImplement_IsAnError(string symbol, string name)
    {
        var error = await Assert.ThrowsAsync<CsqException>(() => solution.ImplsAsync(symbol));
        Assert.Equal($"error: nothing can implement or override {name}; see its uses with csq refs", error.Message);
        Assert.Equal(ExitCodes.Failed, error.ExitCode);
    }
}

public sealed class EditedImplsTests
{
    [Fact]
    public async Task ImplementationsAtAnyDepth_AreListedOnce()
    {
        using var solution = new TestSolution();
        solution.Write("Core/Store.cs", """
            namespace Stores;

            public interface IStore<T>
            {
                T Get(int id);
                int Count { get; }
                void Clear() { }
                static abstract IStore<T> Open();
            }

            public interface INamedStore : IStore<string>
            {
                void IStore<string>.Clear() { }
            }

            public abstract class Base
            {
                public virtual string Get(int id) => "";
            }

            public partial class Named { public virtual int Count => 0; }

            [System.Serializable]
            public partial class Named : Base, INamedStore
            {
                public static IStore<string> Open() => new Named();
            }

            public class Deep : Named
            {
                public override string Get(int id) => "deep";
                public override int Count => 1;
            }

            public record Counted(int Count);

            public record struct Explicit(int Count) : IStore<int>
            {
                int IStore<int>.Get(int id) => id;
                static IStore<int> IStore<int>.Open() => new Explicit(1);
            }
            """);

        async Task AssertImplsAsync(string symbol, string expected) =>
            Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", await solution.ImplsAsync(symbol));

        await AssertImplsAsync("IStore", """
            IStore<>  4 implementations
            Core/Store.cs
             11-14 public interface INamedStore : IStore<string>
             24-27 public partial class Named : Base, INamedStore
             29-33 public class Deep : Named
             37-41 public record struct Explicit(int Count) : IStore<int>
            """);
        await AssertImplsAsync("IStore.Get", """
            IStore<>.Get(int)  3 implementations
            Core/Store.cs
             18 Base: public virtual string Get(int id)
             31 Deep: public override string Get(int id)
             39 Explicit: int IStore<int>.Get(int id)
            """);
        await AssertImplsAsync("IStore.Count", """
            IStore<>.Count  3 implementations
            Core/Store.cs
             21 Named: public virtual int Count { get; }
             32 Deep: public override int Count { get; }
             37 Explicit: int Count
            """);
        await AssertImplsAsync("IStore.Clear", """
            IStore<>.Clear()  1 implementation
            Core/Store.cs
             13 INamedStore: void IStore<string>.Clear()
            """);
        await AssertImplsAsync("IStore.Open", """
            IStore<>.Open()  2 implementations
            Core/Store.cs
             26 Named: public static IStore<string> Open()
             40 Explicit: static IStore<int> IStore<int>.Open()
            """);
        await AssertImplsAsync("Base.Get", """
            Base.Get(int)  1 implementation
            Core/Store.cs
             31 Deep: public override string Get(int id)
            """);
    }

    [Fact]
    public async Task LongList_IsCappedUnlessAllIsAsked()
    {
        using var solution = new TestSolution();
        solution.Write("App/Many.cs", "class Root;\n" + string.Concat(Enumerable.Range(0, 25).Select(i => $"class C{i} : Root;\n")));

        var capped = await solution.ImplsAsync("Root");
        Assert.StartsWith("Root  25 implementations\nApp/Many.cs\n 2 class C0 : Root\n", capped);
        Assert.EndsWith("\n 21 class C19 : Root\n+5 more (--all): App 5\n", capped);
        Assert.EndsWith("\n 26 class C24 : Root\n", await solution.ImplsAsync("Root", all: true));
    }
}
