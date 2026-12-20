using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace SpecAttest.Analyzers.Tests;

public sealed class RequirementLinkAnalyzerTests
{
    private const string FileName = "specattest.requirements.txt";
    private const string Inventory = "  # project requirements\r\n\r\n REQ-ORDER-0010 \r\nship/ready";
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(path => Path.GetFileName(path) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "netstandard.dll")
        .Append(typeof(ImplementsRequirementAttribute).Assembly.Location)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToImmutableArray();

    [Fact]
    public async Task AcceptsMultipleKindsAndBothRolesAcrossSymbols()
    {
        var proofs = string.Join("\n", Enum.GetNames<ProofKind>().Select(kind =>
            $"[VerifiesRequirement(\"ship/ready\", ProofKind.{kind})]"));
        var diagnostics = await AnalyzeAsync($$"""
            [ImplementsRequirement("REQ-ORDER-0010")]
            public class Order
            {
                private const string Rule = "ship/ready";

                [ImplementsRequirement(Rule)]
                public Order() { }

                [ImplementsRequirement(Rule)]
                public int Count { get; set; }

                [ImplementsRequirement(Rule)]
                {{proofs}}
                public void Ship() { }
            }
            """, new Catalog(Inventory));
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"  \"")]
    [InlineData("\"ship/ready \"")]
    public async Task RequiresAnExactNonemptyIdentifier(string expression)
    {
        var diagnostic = Assert.Single(await AnalyzeAsync(
            $"[ImplementsRequirement({expression})] class Order {{ }}", new Catalog(Inventory)));
        Assert.Equal("SAT001", diagnostic.Id);
        Assert.True(diagnostic.Location.IsInSource);
    }

    [Fact]
    public async Task DetectsDuplicatesOnPartialTypesAndIndividualMethods()
    {
        var diagnostics = await AnalyzeAsync("""
            [ImplementsRequirement("ship/ready")]
            partial class Order {}
            [ImplementsRequirement("ship/ready")]
            partial class Order
            {
                [VerifiesRequirement("ship/ready", ProofKind.Positive)]
                [VerifiesRequirement(kind: ProofKind.Positive, requirementId: "ship/ready")]
                public void Test() {}
            }
            """, new Catalog(Inventory));
        Assert.Equal(new[] { "SAT002", "SAT002" }, diagnostics.Select(d => d.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(999)]
    public async Task RejectsUndefinedProofKinds(int kind)
    {
        var diagnostic = Assert.Single(await AnalyzeAsync($$"""
            class Fixture {
                [VerifiesRequirement("ship/ready", (ProofKind)({{kind}}))]
                public void Test() {}
            }
            """, new Catalog(Inventory)));
        Assert.Equal("SAT003", diagnostic.Id);
    }

    [Fact]
    public async Task ReportsOneCatalogWarningEvenWithSeveralAnnotations()
    {
        const string source = """
            [ImplementsRequirement("ship/ready")]
            class Order {
                [VerifiesRequirement("REQ-ORDER-0010", ProofKind.Positive)]
                public void Check() {}
            }
            """;
        AdditionalText[][] invalidCatalogs =
        [
            [],
            [new Catalog(null)],
            [new Catalog("# commentary\n ")],
            [new Catalog(Inventory, "other.txt")],
            [new Catalog(Inventory), new Catalog(Inventory, "folder/" + FileName)]
        ];
        foreach (var catalogs in invalidCatalogs)
        {
            var diagnostic = Assert.Single(await AnalyzeAsync(source, catalogs));
            Assert.Equal("SAT004", diagnostic.Id);
            Assert.Equal(Location.None, diagnostic.Location);
        }
    }

    [Fact]
    public async Task IgnoresUnrelatedAttributeWithSameShortName()
    {
        Assert.Empty(await AnalyzeAsync("""
            namespace Other {
                class ImplementsRequirementAttribute : System.Attribute {
                    public ImplementsRequirementAttribute(string id) {}
                }
                [ImplementsRequirement("")]
                class Order {}
            }
            """));
    }

    [Fact]
    public async Task ChecksExactCaseAndHandlesAliasesAndLocalFunctions()
    {
        var diagnostics = await AnalyzeAsync("""
            using Implements = SpecAttest.ImplementsRequirementAttribute;
            [Implements("SHIP/ready")]
            class Order {
                public void Ship() {
                    [VerifiesRequirement("unknown", ProofKind.Boundary)]
                    static void Test() {}
                    Test();
                }
            }
            """, new Catalog(Inventory));
        Assert.Equal(new[] { "SAT005", "SAT005" }, diagnostics.Select(d => d.Id));
        Assert.Contains(diagnostics, d => d.GetMessage().Contains("SHIP/ready"));
        Assert.Contains(diagnostics, d => d.GetMessage().Contains("unknown"));
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, params AdditionalText[] files)
    {
        var compilation = CSharpCompilation.Create("Fixture",
            [CSharpSyntaxTree.ParseText("using SpecAttest;\n" + source)],
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return await compilation.WithAnalyzers(
            [new RequirementLinkAnalyzer()],
            new AnalyzerOptions(files.ToImmutableArray())).GetAnalyzerDiagnosticsAsync();
    }

    private sealed class Catalog(string? content, string path = FileName) : AdditionalText
    {
        public override string Path => path;
        public override SourceText? GetText(CancellationToken cancellationToken = default) =>
            content == null ? null : SourceText.From(content);
    }
}
