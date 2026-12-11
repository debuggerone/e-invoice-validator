namespace EInvoice.Validation;

public enum InvoiceSyntax
{
    UblInvoice, UblCreditNote, CrossIndustryInvoice, CrossDomainAcknowledgementAndResponse, EdifactInvoic
}
public sealed record ProfileIdentity(InvoiceSyntax Syntax, string SpecificationId, string? ProcessId);
public sealed record ProfileDetectionResult(ProfileIdentity? Identity, Issue? Error);
