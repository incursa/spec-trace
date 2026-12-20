using System.Xml;
using System.Xml.Linq;

namespace SpecAttest.Proof;

internal sealed class TrxIndex
{
    private readonly Dictionary<TestKey, List<string>> outcomes = new();
    private readonly Dictionary<string, string> sources = new(StringComparer.OrdinalIgnoreCase);

    internal TrxIndex(IEnumerable<string>? assemblies = null)
    {
        foreach (string path in assemblies ?? [])
            sources.Add(Path.GetFileName(path), Path.GetFullPath(path).Replace('\\', '/'));
    }

    internal void Read(Stream input)
    {
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var root = XElement.Load(reader);
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        if (root.Name != ns + "TestRun" ||
            root.Elements(ns + "TestDefinitions").SingleOrDefault() is not XElement definitions ||
            root.Elements(ns + "Results").SingleOrDefault() is not XElement results)
            throw new InvalidDataException("Expected a Visual Studio 2010 TRX document with definitions and results.");

        // Resolve by the adapter's test ID. Display names can include arguments
        // or be completely unrelated to the method under test.
        var tests = new Dictionary<string, TestKey>();
        foreach (var test in definitions.Elements(ns + "UnitTest"))
        {
            var method = test.Elements(ns + "TestMethod").Single();
            var path = Required(method, "codeBase").Replace('\\', '/');
            string file = Path.GetFileName(path);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (sources.TryGetValue(file, out string? previous) && !string.Equals(previous, path, comparison))
                throw new InvalidDataException($"Ambiguous assembly paths for {file}.");
            sources[file] = path;
            var key = new TestKey(file, Required(method, "className"), Required(method, "name"));
            if (!tests.TryAdd(Required(test, "id"), key))
                throw new InvalidDataException("Duplicate TRX test ID.");
        }

        var executed = new HashSet<string>();
        foreach (var row in results.Descendants(ns + "UnitTestResult"))
        {
            string id = Required(row, "testId");
            if (!tests.TryGetValue(id, out var key))
                throw new InvalidDataException($"Unknown TRX test ID {id}.");
            Add(key, Required(row, "outcome"));
            executed.Add(id);
        }
        foreach (var (id, key) in tests)
            if (!executed.Contains(id)) Add(key, "Missing");

        static string Required(XElement element, string name) =>
            (string?)element.Attribute(name) is { Length: > 0 } value
                ? value : throw new InvalidDataException($"Missing TRX attribute {name}.");

        void Add(TestKey key, string result)
        {
            if (!outcomes.TryGetValue(key, out var rows)) outcomes[key] = rows = new();
            rows.Add(result);
        }
    }

    internal string Status(Link link)
    {
        if (link.Test is null) return "observed";
        if (link.Ambiguous) return "unsupported";
        if (!outcomes.TryGetValue(link.Test, out var rows)) return "not_observed";
        if (rows.Any(row => row is "Failed" or "Error" or "Timeout" or "Aborted")) return "failed";
        return rows.All(row => row == "Passed") ? "passed" : "not_observed";
    }
}
