using System.Text;
using System.Text.Json;
using Xunit;

namespace SpecAttest.Proof.Tests;

public sealed class ProofTests
{
    private static string AssemblyPath => typeof(EvidenceFixture).Assembly.Location;
    private static readonly TestKey Key = new("sample.dll", "Demo.Work", "Check");
    private static readonly Link Verification = new("demo-task", "state_transition", "Demo.Work.Check", Key);

    [Fact]
    public void MetadataLinksRetainExplicitPairsAndSourceSymbols()
    {
        using var stream = File.OpenRead(AssemblyPath);
        var links = AssemblyIndex.Read(Path.GetFileName(AssemblyPath), stream).ToList();
        Assert.Equal(5, links.Count);
        Assert.Contains(links, x => x.Reference.Contains(".Amount#") && x.Test is null);
        Assert.Contains(links, x => x.Id == "REQ-DEMO-0001" && x.Kind == "negative");
        Assert.Contains(links, x => x.Id == "REQ-DEMO-0002" && x.Kind == "boundary");
        Assert.DoesNotContain(links, x => x.Id == "REQ-DEMO-0002" && x.Kind == "negative");
    }

    [Theory]
    [InlineData("Passed", "passed")]
    [InlineData("NotExecuted", "not_observed")]
    [InlineData("Unexpected", "not_observed")]
    [InlineData(null, "not_observed")]
    [InlineData("Failed", "failed")]
    public void EveryDeclaredCaseMustPass(string? secondOutcome, string expected)
    {
        var index = new TrxIndex();
        using var trx = Report(secondOutcome);
        index.Read(trx);
        Assert.Equal(expected, index.Status(Verification));
    }

    [Fact]
    public void DistinctAssembliesOverloadsAndDifferentClassesNeverInheritAPass()
    {
        var index = new TrxIndex();
        using var trx = Report("Passed");
        index.Read(trx);
        Assert.Equal("unsupported", index.Status(Verification with { Ambiguous = true }));
        Assert.Equal("not_observed", index.Status(Verification with { Test = Key with { Assembly = "other.dll" } }));
        Assert.Equal("not_observed", index.Status(Verification with { Test = Key with { Class = "Other.Work" } }));
        Assert.Equal("not_observed", index.Status(Verification with { Test = Key with { Method = "Other" } }));
    }

    [Fact]
    public void RepeatedRunCannotEraseFailure()
    {
        var index = new TrxIndex();
        using var first = Report("Failed");
        using var retry = Report("Passed");
        index.Read(first);
        index.Read(retry);
        Assert.Equal("failed", index.Status(Verification));
    }

    [Fact]
    public void AmbiguousAssembliesAreRejected()
    {
        var index = new TrxIndex();
        using var first = Report("Passed");
        using var second = Report("Passed", "/other/sample.dll");
        index.Read(first);
        Assert.Throws<InvalidDataException>(() => index.Read(second));
    }

    [Fact]
    public void StaticLinksNeverCountAsExecutedEvidence()
    {
        string output = Path.GetTempFileName();
        try
        {
            Assert.Equal(2, Program.Main(["--assembly", AssemblyPath, "--output", output, "--require-passed"]));
            using var json = JsonDocument.Parse(File.ReadAllText(output));
            var observations = json.RootElement.GetProperty("requirements").EnumerateArray()
                .SelectMany(r => r.GetProperty("observations").EnumerateArray()).ToArray();
            Assert.Equal(5, observations.Length);
            Assert.All(observations, row => Assert.Equal(
                row.GetProperty("kind").GetString() == "implementation" ? "observed" : "not_collected",
                row.GetProperty("status").GetString()));
            Assert.Equal(64, json.RootElement.GetProperty("x_inputs")[0].GetProperty("sha256").GetString()!.Length);
        }
        finally
        {
            File.Delete(output);
        }
    }

    [Fact]
    public void SameFileNameInAnotherDirectoryCannotClaimAPass()
    {
        var index = new TrxIndex([Path.GetFullPath("sample.dll")]);
        using var other = Report("Passed", "/alternate/sample.dll");
        Assert.Throws<InvalidDataException>(() => index.Read(other));
    }

    [Fact]
    public void CannotOverwriteAnInput()
    {
        string output = Path.GetTempFileName();
        try
        {
            File.WriteAllText(output, "untouched");
            Assert.Equal(1, Program.Main(["--assembly", AssemblyPath, "--trx", output, "--output", output]));
            Assert.Equal("untouched", File.ReadAllText(output));
        }
        finally
        {
            File.Delete(output);
        }
    }

    private static Stream Report(string? outcome, string path = "/build/sample.dll")
    {
        string second = outcome is null ? "" : $"<UnitTestResult testId=\"b\" outcome=\"{outcome}\" />";
        string xml = $"""
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testId="a" outcome="Passed" />
                {second}
              </Results>
              <TestDefinitions>
                <UnitTest id="a"><TestMethod codeBase="{path}" className="Demo.Work" name="Check" /></UnitTest>
                <UnitTest id="b"><TestMethod codeBase="{path}" className="Demo.Work" name="Check" /></UnitTest>
              </TestDefinitions>
            </TestRun>
            """;
        return new MemoryStream(Encoding.UTF8.GetBytes(xml));
    }
}
