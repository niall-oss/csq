using Csq.Query;
using Microsoft.CodeAnalysis.CSharp;

namespace Csq.Tests;

public sealed class OutlineTests
{
    private static string OutlineOf(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken);
        return Outline.Of(tree.GetRoot(TestContext.Current.CancellationToken), tree.GetText(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("class A : B, IC { }", "class A : B, IC")]
    [InlineData("class A<T>(int x) where T : class;", "class A<T>(int x) where T : class")]
    [InlineData("enum E : byte { }", "enum E : byte")]
    [InlineData("delegate void D(int x);", "delegate void D(int x)")]
    public void Types(string source, string signature) => Assert.Equal($" 1 {signature}\n", OutlineOf(source));

    [Theory]
    [InlineData("const int A = 1 + 2;", "const int A = 1 + 2")]
    [InlineData("static readonly int[] a = [1], b;", "static readonly int[] a, b")]
    [InlineData("event Action? E;", "event Action? E")]
    [InlineData("event Action E { add { } remove { } }", "event Action E")]
    [InlineData("int P { get => 1; private set { } }", "int P { get; private set; }")]
    [InlineData("int P => 1;", "int P { get; }")]
    [InlineData("A(int x) : base(x) { }", "A(int x)")]
    [InlineData("static A operator +(A a, A b) => a;", "static A operator +(A a, A b)")]
    [InlineData("T M<T>(string s = \"{\") where T : new() { }", "T M<T>(string s = \"{\") where T : new()")]
    [InlineData("abstract void M(int a /* why */, int b);", "abstract void M(int a, int b)")]
    public void Members(string source, string signature) => Assert.Equal($" 1 class A\n  1 {signature}\n", OutlineOf($"class A {{ {source} }}"));

    [Fact]
    public void AttributesAndLineBreaksAreLeftOut() =>
        Assert.Equal(" 1-8 class A\n  4-7 void M(int a, int b)\n", OutlineOf("class A\n{\n    [Fact]\n    void M(\n        int a,\n        int b)\n    { }\n}"));

    [Fact]
    public void EnumMembers_ShareALine() => Assert.Equal(" 1 enum E\n  A, B = 4\n", OutlineOf("enum E { [X] A, B = 4 }"));

    [Fact]
    public void TopLevelStatements_AreOneEntry() =>
        Assert.Equal(" 1-3 (top level)\n 2 void F()\n 4 class A\n", OutlineOf("F();\nvoid F() { }\nF();\nclass A { }"));
}
