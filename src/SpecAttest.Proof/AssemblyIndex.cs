using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace SpecAttest.Proof;

internal sealed record TestKey(string Assembly, string Class, string Method);

internal sealed record Link(string Id, string Kind, string Reference, TestKey? Test, bool Ambiguous = false);

internal static class AssemblyIndex
{
    // Read CLI metadata directly. Loading the target or resolving its dependencies
    // could execute target module initializers or attribute constructors.
    internal static IEnumerable<Link> Read(string fileName, Stream input)
    {
        using var image = new PEReader(input, PEStreamOptions.LeaveOpen);
        var metadata = image.GetMetadataReader();
        foreach (var typeHandle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(typeHandle);
            string name = TypeName(metadata, typeHandle);
            foreach (var link in Decode(typeHandle, name, type.GetCustomAttributes()))
                yield return link;

            foreach (var handle in type.GetProperties())
            {
                var property = metadata.GetPropertyDefinition(handle);
                foreach (var link in Decode(handle, name + "." + metadata.GetString(property.Name), property.GetCustomAttributes()))
                    yield return link;
            }

            // TRX method identifiers have no overload signature. Include unannotated
            // overloads when checking whether a match is unique.
            foreach (var group in type.GetMethods().GroupBy(h => metadata.GetMethodDefinition(h).Name))
            {
                var key = new TestKey(fileName, name, metadata.GetString(group.Key));
                foreach (var handle in group)
                {
                    var method = metadata.GetMethodDefinition(handle);
                    foreach (var link in Decode(handle, name + "." + key.Method, method.GetCustomAttributes(), key, group.Count() > 1))
                        yield return link;
                }
            }
        }

        IEnumerable<Link> Decode(EntityHandle symbol, string displayName, CustomAttributeHandleCollection handles,
            TestKey? key = null, bool overloaded = false)
        {
            foreach (var handle in handles)
            {
                var attribute = metadata.GetCustomAttribute(handle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
                var member = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (member.Parent.Kind != HandleKind.TypeReference) continue;
                var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
                if (!metadata.StringComparer.Equals(owner.Namespace, "SpecAttest") ||
                    owner.ResolutionScope.Kind != HandleKind.AssemblyReference ||
                    !metadata.StringComparer.Equals(metadata.GetAssemblyReference((AssemblyReferenceHandle)owner.ResolutionScope).Name,
                        "SpecAttest.Annotations")) continue;

                bool verifier = metadata.StringComparer.Equals(owner.Name, nameof(VerifiesRequirementAttribute));
                if (!verifier && !metadata.StringComparer.Equals(owner.Name, nameof(ImplementsRequirementAttribute))) continue;

                var blob = metadata.GetBlobReader(attribute.Value);
                if (blob.ReadUInt16() != 1) throw new InvalidDataException("Invalid custom attribute prolog.");
                string? id = blob.ReadSerializedString();
                if (string.IsNullOrWhiteSpace(id) || id.Trim() != id)
                    throw new InvalidDataException($"Invalid requirement identifier on {displayName}.");

                string kind = "implementation";
                if (verifier)
                {
                    if (key is null) throw new InvalidDataException($"Verification requires a method on {displayName}.");
                    var value = (ProofKind)blob.ReadInt32();
                    if (!Enum.IsDefined(value)) throw new InvalidDataException($"Unknown proof kind on {displayName}.");
                    kind = System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
                }
                if (blob.ReadUInt16() != 0 || blob.RemainingBytes != 0)
                    throw new InvalidDataException($"Unsupported annotation format on {displayName}.");

                string reference = $"{fileName}::{displayName}#{MetadataTokens.GetToken(symbol):X8}";
                yield return new Link(id, kind, reference, verifier ? key : null, verifier && overloaded);
            }
        }
    }

    private static string TypeName(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var names = new Stack<string>();
        var seen = new HashSet<TypeDefinitionHandle>();
        while (seen.Add(handle))
        {
            var type = metadata.GetTypeDefinition(handle);
            names.Push(metadata.GetString(type.Name));
            handle = type.GetDeclaringType();
            if (handle.IsNil)
            {
                string ns = metadata.GetString(type.Namespace);
                return (ns.Length == 0 ? "" : ns + ".") + string.Join("+", names);
            }
        }
        throw new InvalidDataException("Cyclic declaring types.");
    }
}
