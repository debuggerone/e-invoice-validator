// Creates and validates Peppol response documents.

using EInvoice.Validation;

namespace Peppol.Client;

public sealed record ValidatedResponseDocument<T>(T Document, byte[] Xml, Result Validation);

/// <summary>Generates and reads T111/T71 documents with explicit pinned profile validation.</summary>
public sealed class PeppolResponseService
{
    private readonly PeppolResponseRules _rules;
    public PeppolResponseService(PeppolResponseRules rules) => _rules = rules ?? throw new ArgumentNullException(nameof(rules));

    public ValidatedResponseDocument<PeppolInvoiceResponse> WriteInvoiceResponse(InvoiceResponseDraft draft)
    {
        var xml = PeppolInvoiceResponseWriter.Write(draft);
        return ReadInvoiceResponse(xml);
    }

    public ValidatedResponseDocument<PeppolInvoiceResponse> ReadInvoiceResponse(ReadOnlyMemory<byte> input)
    {
        if (input.IsEmpty || input.Length > 4 * 1024 * 1024)
            throw new InvalidDataException("Invalid response document size.");
        var xml = input.ToArray();
        var result = _rules.ValidateInvoiceResponse(xml);
        if (!result.IsValid)
            throw new InvalidDataException("Invoice response failed the configured profile validation.");
        return new ValidatedResponseDocument<PeppolInvoiceResponse>(PeppolInvoiceResponse.Parse(xml), xml, result);
    }

    public ValidatedResponseDocument<PeppolMessageLevelResponse> WriteMessageResponse(PeppolMessageLevelResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return ReadMessageResponse(response.Write());
    }

    public ValidatedResponseDocument<PeppolMessageLevelResponse> ReadMessageResponse(ReadOnlyMemory<byte> input)
    {
        if (input.IsEmpty || input.Length > 4 * 1024 * 1024)
            throw new InvalidDataException("Invalid response document size.");
        var xml = input.ToArray();
        var result = _rules.ValidateMessageResponse(xml);
        if (!result.IsValid)
            throw new InvalidDataException("Message response failed the configured profile validation.");
        return new ValidatedResponseDocument<PeppolMessageLevelResponse>(PeppolMessageLevelResponse.Parse(xml), xml, result);
    }
}
