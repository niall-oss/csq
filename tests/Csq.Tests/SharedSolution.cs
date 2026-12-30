namespace Csq.Tests;

/// <summary>One loaded copy of the fixture for every test that only reads it. A test that edits files needs its own.</summary>
[CollectionDefinition(Name)]
public sealed class SharedSolution : ICollectionFixture<TestSolution>
{
    public const string Name = "Shared solution";
}
