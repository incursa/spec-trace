# Trace .NET behavior to requirements

Use stable, case-sensitive IDs from your own catalog. There is no RFC dependency.
The C# analyzer checks references during compilation. The proof tool correlates compiled
declarations with test results. An attestation still requires a review of the assertions,
the requirement revisions, the scope of the run and any other required evidence.

## Declare each link

Reference SpecAttest.Annotations in both projects. Reference SpecAttest.Analyzers
with `PrivateAssets="all"` in each project that declares links. Add a UTF-8 file
named `specattest.requirements.txt` to each as an MSBuild `AdditionalFiles` item.
Use one ID per line. Blank lines and whole-line # comments are ignored.
Generate this file from your versioned inventory so spelling errors cannot enter both
the code and the catalog unnoticed.

```xml
<ItemGroup>
  <AdditionalFiles Include="specattest.requirements.txt" />
</ItemGroup>
<PropertyGroup>
  <WarningsAsErrors>$(WarningsAsErrors);SAT001;SAT002;SAT003;SAT004;SAT005</WarningsAsErrors>
</PropertyGroup>
```

SAT001 checks empty and padded IDs, SAT002 duplicate associations, SAT003 invalid kinds,
SAT004 missing or unreadable catalogs and SAT005 unknown IDs. These diagnostics cover
explicit links in handwritten C# code. Use a policy to detect missing links.

For example, a shipment can contain at most ten items. Put `REQ-SHIPPING-0001` in the catalog.

```csharp
using SpecAttest;

public static class Shipment
{
    [ImplementsRequirement("REQ-SHIPPING-0001")]
    public static bool Fits(int count) => count >= 0 && count <= 10;
}
```

```csharp
using SpecAttest;
using Xunit;

public class ShipmentTests
{
    [Fact]
    [VerifiesRequirement("REQ-SHIPPING-0001", ProofKind.Positive)]
    [VerifiesRequirement("REQ-SHIPPING-0001", ProofKind.Boundary)]
    public void AcceptsFullShipment() => Assert.True(Shipment.Fits(10));

    [Fact]
    [VerifiesRequirement("REQ-SHIPPING-0001", ProofKind.Negative)]
    public void RejectsExcess() => Assert.False(Shipment.Fits(11));
}
```

Each method can exercise several requirements with different kinds. Each attribute
pairs one ID with one kind. Keep the runner's test attributes. The annotations have no
test framework dependency. When adding annotations to a shipping assembly, either
ship its annotation dependency or build a separate instrumented configuration.

## Collect and check

For a local build use `dotnet pack` on each of the three projects under `src`, pointing
`--output` at a private feed. Reference the two packages from that feed and install
SpecAttest.Proof as a .NET tool, or run it from its project. The collector runs on
.NET 8 and reads assembly metadata without loading the target code.

Keep the policy under review alongside the requirement versions. Example `policy.json`:

```json
{"requirements":[{"id":"REQ-SHIPPING-0001","version":1,"kinds":["positive","negative","boundary"]}]}
```

Kinds are positive, negative, boundary, property, fuzz, state_transition,
interoperability, network_simulation, soak and benchmark. A benchmark annotation
alone does not measure performance or check a threshold.

```sh
dotnet test Shipping.Tests -c Release --logger "trx;LogFileName=run.trx" --results-directory results
specattest-proof --assembly Shipping.Tests/bin/Release/net8.0/Shipping.dll \
  --assembly Shipping.Tests/bin/Release/net8.0/Shipping.Tests.dll \
  --trx results/run.trx --policy policy.json --require-passed --output results/proof.json
```

Stop on a failing test command. Use fresh results and the same absolute test assembly
path the adapter recorded. You can repeat `--assembly` and `--trx`. Use unique assembly
file names. Without TRX the index reports declarations only. The gate requires passing
verification links. With a policy it additionally checks the inventory, implementation
links and requested proof kinds. Missing, skipped, ambiguous and failing observations
cannot supply passing proof. Exit code 1 indicates invalid input and 2 an unmet gate.

Inspect the generated observations before feeding them into an attestation. TRX
provides the results that the adapter emitted. It cannot establish whether undiscovered
theory rows were expected, whether an assertion proves its intended rule, or whether a
file at the same path was replaced. Keep the inputs with their hashes, source revision,
policy and build provenance. The policy supplies version pins. Verify them against the
source of truth. Use standard-compatible requirement IDs for standard schema validation.
