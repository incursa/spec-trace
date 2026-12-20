using System.Text;
using Xunit;

namespace SpecAttest.Proof.Tests;

public sealed class PolicyTests
{
    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"id":"a","version":1,"kinds":["positive","negative"],"kinds":["positive"]}]""")]
    [InlineData("""[{"id":"a","version":1,"kinds":[]}]""")]
    [InlineData("""[{"id":"","version":1,"kinds":["negative"]}]""")]
    [InlineData("""[{"id":"a","version":0,"kinds":["negative"]}]""")]
    [InlineData("""[{"id":"a","version":1,"kinds":["positive","positive"]}]""")]
    [InlineData("""[{"id":"a","version":1,"kinds":["Positive"]}]""")]
    [InlineData("""[{"id":"a","version":1,"kinds":["positive"]},{"id":"a","version":1,"kinds":["negative"]}]""")]
    public void InvalidPolicyCannotProduceAnEmptyPass(string rules) =>
        Assert.Throws<InvalidDataException>(() => Parse(rules));

    [Fact]
    public void MissingKindsMissingImplementationAndOutOfScopeLinksAreSeparateGaps()
    {
        var policy = Parse("""[{"id":"a","version":2,"kinds":["positive","state_transition"]}]""");
        var positive = new Link("a", "positive", "test", new TestKey("tests.dll", "Sample", "Case"));
        var implementation = new Link("a", "implementation", "work", null);
        Assert.Equal(2, policy.Version("a"));
        Assert.Null(policy.Version("b"));
        Assert.Equal(3, policy.Missing([positive, implementation with { Id = "b" }]).Count());
        Assert.Empty(policy.Missing([positive, implementation, positive with { Kind = "state_transition" }]));
    }

    private static ProofPolicy Parse(string rules)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("{\"requirements\":" + rules + "}"));
        return ProofPolicy.Read(stream);
    }
}
