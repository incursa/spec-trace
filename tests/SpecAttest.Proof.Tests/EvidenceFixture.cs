using Xunit;

namespace SpecAttest.Proof.Tests;

[ImplementsRequirement("REQ-DEMO-0001")]
public sealed class EvidenceFixture
{
    [ImplementsRequirement("REQ-DEMO-0002")]
    public int Amount { get; } = 3;

    [Fact]
    [VerifiesRequirement("REQ-DEMO-0001", ProofKind.Positive)]
    public void DefaultAmount() => Assert.Equal(3, Amount);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [VerifiesRequirement("REQ-DEMO-0002", ProofKind.Boundary)]
    [VerifiesRequirement("REQ-DEMO-0001", ProofKind.Negative)]
    public void RejectOtherAmounts(int amount) => Assert.NotEqual(amount, Amount);
}
