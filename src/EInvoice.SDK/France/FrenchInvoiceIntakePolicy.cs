// Assesses the French minimum invoice intake capacity without claiming that a document was validated.

using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Outcome of comparing an invoice's complete transmitted size with the intake policy and actual capacity.</summary>
public enum FrenchInvoiceIntakeOutcome
{
    /// <summary>The document is within both the French threshold and the configured capacity.</summary>
    WithinCapacity,
    /// <summary>The total exceeds the French minimum threshold and needs an operator-specific decision.</summary>
    AboveFrenchThreshold,
    /// <summary>The document is within the French threshold but exceeds the configured capacity.</summary>
    InsufficientCapacity
}

/// <summary>Size admission for a complete French invoice, including its accompanying attachments.</summary>
public static class FrenchInvoiceIntakePolicy
{
    /// <summary>The French intake threshold expressed in decimal bytes.</summary>
    public const long ThresholdBytes = 100_000_000;

    /// <summary>Invoice XML limits matching the French intake threshold; capacity and attachments need separate assessment.</summary>
    public static XmlInputLimits DefaultInvoiceXmlLimits => new((int)ThresholdBytes, ThresholdBytes) { MaxNodes = XmlInputLimits.HardMaxNodes };

    /// <summary>Compares the total transmitted size with the actual available processing capacity.</summary>
    /// <remarks>Above the threshold, the operator may apply its own policy. This method does not parse or validate an invoice.</remarks>
    public static FrenchInvoiceIntakeOutcome Assess(long invoiceBytes, long attachmentBytes, long processingCapacityBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(invoiceBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(attachmentBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processingCapacityBytes);
        var total = checked(invoiceBytes + attachmentBytes);
        if (total > ThresholdBytes) return FrenchInvoiceIntakeOutcome.AboveFrenchThreshold;
        return total > processingCapacityBytes ? FrenchInvoiceIntakeOutcome.InsufficientCapacity : FrenchInvoiceIntakeOutcome.WithinCapacity;
    }
}
