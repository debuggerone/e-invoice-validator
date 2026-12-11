// Explicit resource limits for XML input, independent of rule and diagnostic assets.

namespace EInvoice.Validation;

/// <summary>Bounded XML input limits. Defaults preserve the existing deployment limits.</summary>
public sealed record XmlInputLimits(int MaxBytes = 40_000_000, long MaxCharacters = 20_000_000)
{
    /// <summary>Maximum XML nodes and attributes.</summary>
    public int MaxNodes { get; init; } = 500_000;
    /// <summary>Maximum XML nesting depth.</summary>
    public int MaxDepth { get; init; } = 128;
    /// <summary>Largest opt-in XML structure limits.</summary>
    public const int HardMaxNodes = 4_000_000;
    public const int HardMaxDepth = 128;

    /// <summary>Largest opt-in input limit supported by the validation engine.</summary>
    public const int HardMaxBytes = 100_000_000;

    internal void Validate()
    {
        if (MaxBytes is < 1 or > HardMaxBytes || MaxCharacters is < 1 or > HardMaxBytes ||
            MaxNodes is < 1 or > HardMaxNodes || MaxDepth is < 1 or > HardMaxDepth)
            throw new ArgumentOutOfRangeException(nameof(XmlInputLimits));
    }
}
