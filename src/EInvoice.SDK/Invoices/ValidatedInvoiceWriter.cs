// Serializes invoice documents after validation.

using System.Xml;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public sealed record InvoiceWriteResult(byte[]? Xml, Result Validation)
{
    public bool Succeeded => Xml is not null && Validation.IsValid;
}

/// <summary>Serializes a modeled invoice and requires validation using an explicitly selected trusted rule package.</summary>
public sealed class ValidatedInvoiceWriter
{
    private readonly EInvoiceSdk sdk;

    public ValidatedInvoiceWriter(EInvoiceSdk sdk) => this.sdk = sdk ?? throw new ArgumentNullException(nameof(sdk));

    public InvoiceWriteResult Write(InvoiceDocument document, string ruleVersion)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(ruleVersion))
            throw new ArgumentException("Rule version is required.", nameof(ruleVersion));
        try
        {
            var xml = InvoiceXml.Write(document);
            var validation = sdk.Validate(xml, ruleVersion);
            return new(validation.IsValid ? xml : null, validation);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or XmlException)
        {
            return new(null, new Result([new Issue("serialization", "error", "Invoice serialization or validation failed (" + ex.GetType().Name + ").")], false));
        }
    }
}
