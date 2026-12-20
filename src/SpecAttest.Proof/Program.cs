using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;

namespace SpecAttest.Proof;

internal static class Program
{
    private const string Usage = "specattest-proof --assembly <file> ... [--trx <file> ...] --output <file> [--require-passed [--policy <file.json>]]";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    internal static int Main(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine(Usage);
            return 0;
        }
        try
        {
            var assemblies = new List<string>();
            var results = new List<string>();
            string? output = null, policyPath = null;
            bool gate = false;
            for (int i = 0; i < args.Length; i++)
            {
                string NextPath()
                {
                    if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException(Usage);
                    return Path.GetFullPath(args[i]);
                }
                switch (args[i])
                {
                    case "--assembly": assemblies.Add(NextPath()); break;
                    case "--trx": results.Add(NextPath()); break;
                    case "--policy" when policyPath is null: policyPath = NextPath(); break;
                    case "--output" when output is null: output = NextPath(); break;
                    case "--require-passed": gate = true; break;
                    default: throw new ArgumentException(Usage);
                }
            }
            if (assemblies.Count == 0 || output is null) throw new ArgumentException(Usage);
            if (policyPath is not null && !gate) throw new ArgumentException("--policy requires --require-passed.");
            if (assemblies.Concat(results).Append(policyPath).Contains(output, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("Output must differ from every input.");
            if (assemblies.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != assemblies.Count)
                throw new ArgumentException("Assembly file names must be unique.");

            var inputs = new List<object>();
            var links = new List<Link>();
            var trx = new TrxIndex(assemblies);
            ProofPolicy? policy = null;
            foreach (var file in assemblies.Concat(results).Concat(policyPath is null ? [] : new[] { policyPath }))
            {
                using var stream = File.OpenRead(file);
                bool assembly = assemblies.Contains(file);
                string name = Path.GetFileName(file);
                inputs.Add(new
                {
                    file = name,
                    type = file == policyPath ? "policy" : assembly ? "assembly" : "trx",
                    sha256 = Convert.ToHexString(SHA256.HashData(stream))
                });
                stream.Position = 0;
                if (file == policyPath) policy = ProofPolicy.Read(stream);
                else if (assembly) links.AddRange(AssemblyIndex.Read(name, stream));
                else trx.Read(stream);
            }

            string[] gaps = policy?.Missing(links).ToArray() ?? [];
            foreach (string gap in gaps) Console.Error.WriteLine(gap);
            if (links.Count == 0 && policy is not null) return 2;
            if (links.Count == 0) throw new InvalidDataException("No SpecAttest annotations found.");
            string Status(Link link) => link.Test is not null && results.Count == 0 ? "not_collected" : trx.Status(link);
            var snapshot = new
            {
                snapshot_id = $"dotnet-{Guid.NewGuid():N}",
                generated_at = DateTime.UtcNow,
                producer = new { name = "SpecAttest.Proof", version = typeof(Program).Assembly.GetName().Version!.ToString() },
                x_inputs = inputs,
                x_policy_gaps = policy is null ? null : gaps,
                requirements = links.GroupBy(link => link.Id).OrderBy(group => group.Key, StringComparer.Ordinal)
                    .Select(group => new
                    {
                        requirement_id = group.Key,
                        x_requirement_version = policy?.Version(group.Key),
                        observations = group.GroupBy(link => (link.Kind, Status: Status(link)))
                            .Select(set => new
                            {
                                kind = set.Key.Kind,
                                status = set.Key.Status,
                                refs = set.Select(link => link.Reference).Distinct().Order(StringComparer.Ordinal)
                            })
                    })
            };
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            // Replace the directory entry only after serialization completes. Opening
            // the destination for writing could truncate a hard-linked input.
            string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    JsonSerializer.Serialize(stream, snapshot, Json);
                File.Move(temporary, output, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }

            int verifiers = links.Count(link => link.Test is not null);
            int passed = links.Count(link => Status(link) == "passed");
            Console.WriteLine($"Indexed {links.Count} links. Passed verification links: {passed}/{verifiers}.");
            return gate && (gaps.Length > 0 || verifiers == 0 || passed != verifiers) ? 2 : 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or
            InvalidDataException or BadImageFormatException or XmlException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
