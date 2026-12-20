using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpecAttest.Proof;

internal sealed class ProofPolicy
{
    internal sealed record Rule(string Id, int Version, string[] Kinds);
    private sealed record Manifest(Rule[] Requirements);
    private static readonly HashSet<string> AllowedKinds = Enum.GetNames<ProofKind>()
        .Select(JsonNamingPolicy.SnakeCaseLower.ConvertName).ToHashSet(StringComparer.Ordinal);

    private readonly Dictionary<string, Rule> rules = new(StringComparer.Ordinal);
    private ProofPolicy() { }

    internal static ProofPolicy Read(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        RejectDuplicateKeys(document.RootElement);
        var manifest = document.RootElement.Deserialize<Manifest>(new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        });
        if (manifest?.Requirements is not { Length: > 0 }) throw new InvalidDataException("Empty proof policy.");
        var policy = new ProofPolicy();
        foreach (var rule in manifest.Requirements)
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.Id) || rule.Id.Trim() != rule.Id ||
                rule.Version <= 0 || rule.Kinds is not { Length: > 0 } ||
                rule.Kinds.Any(kind => !AllowedKinds.Contains(kind)) ||
                rule.Kinds.Distinct().Count() != rule.Kinds.Length || !policy.rules.TryAdd(rule.Id, rule))
                throw new InvalidDataException($"Invalid or duplicate proof policy requirement '{rule?.Id}'.");
        }
        return policy;
    }

    // An overwritten kinds or requirements array would silently weaken the gate.
    private static void RejectDuplicateKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in element.EnumerateObject())
            {
                if (!names.Add(field.Name)) throw new InvalidDataException($"Repeated policy field '{field.Name}'.");
                RejectDuplicateKeys(field.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) RejectDuplicateKeys(item);
        }
    }

    internal int? Version(string id) => rules.GetValueOrDefault(id)?.Version;

    internal IEnumerable<string> Missing(IReadOnlyCollection<Link> links)
    {
        var available = links.Select(link => (link.Id, link.Kind)).ToHashSet();
        foreach (var id in links.Select(link => link.Id).Distinct().Except(rules.Keys))
            yield return $"No policy entry for {id}.";
        foreach (var rule in rules.Values)
        {
            foreach (var kind in rule.Kinds.Prepend("implementation"))
                if (!available.Contains((rule.Id, kind))) yield return $"Missing {kind} link for {rule.Id}.";
        }
    }
}
