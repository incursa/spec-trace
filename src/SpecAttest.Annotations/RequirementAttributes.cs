using System;

namespace SpecAttest;

/// <summary>Identifies the behavior implemented by a declaration. This is a trace link only.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method |
    AttributeTargets.Property | AttributeTargets.Constructor | AttributeTargets.Interface |
    AttributeTargets.Enum, AllowMultiple = true, Inherited = false)]
public sealed class ImplementsRequirementAttribute : Attribute
{
    /// <summary>Links the declaration to a stable identifier in the consuming project.</summary>
    public ImplementsRequirementAttribute(string requirementId) => RequirementId = requirementId;

    /// <summary>The exact, case-sensitive requirement key.</summary>
    public string RequirementId { get; }
}

/// <summary>Declares the intended evidence for one requirement. Execution results are recorded separately.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class VerifiesRequirementAttribute : Attribute
{
    /// <summary>Specifies one requirement and proof kind together. Repeat for additional pairs.</summary>
    public VerifiesRequirementAttribute(string requirementId, ProofKind kind)
    {
        RequirementId = requirementId;
        Kind = kind;
    }

    /// <summary>The exact, case-sensitive requirement key.</summary>
    public string RequirementId { get; }

    /// <summary>The scenario this method exercises for this specific requirement.</summary>
    public ProofKind Kind { get; }
}

/// <summary>Stable categories of verification intent. Values are not flags.</summary>
public enum ProofKind
{
    /// <summary>Expected behavior for a valid case.</summary>
    Positive = 1,
    /// <summary>Forbidden behavior or invalid input.</summary>
    Negative = 2,
    /// <summary>Behavior at a limit or directly on either side.</summary>
    Boundary = 3,
    /// <summary>An invariant evaluated across generated cases.</summary>
    Property = 4,
    /// <summary>Behavior across a fuzz corpus or generated input stream.</summary>
    Fuzz = 5,
    /// <summary>Allowed or rejected transitions between states.</summary>
    StateTransition = 6,
    /// <summary>Interaction with an independent implementation.</summary>
    Interoperability = 7,
    /// <summary>Behavior under controlled network conditions.</summary>
    NetworkSimulation = 8,
    /// <summary>Behavior under sustained load or over time.</summary>
    Soak = 9,
    /// <summary>A measurement requiring evaluation against a performance criterion.</summary>
    Benchmark = 10
}
