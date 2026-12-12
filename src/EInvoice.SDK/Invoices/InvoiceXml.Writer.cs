using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    public static byte[] Write(InvoiceDocument document) => WriteCore(document, null);

    /// <summary>Writes XML under explicit output and supporting-document byte limits.</summary>
    public static byte[] Write(InvoiceDocument document, InvoiceReadLimits limits)
    {
        ValidateLimits(limits);
        return WriteCore(document, limits);
    }

    private static byte[] WriteCore(InvoiceDocument document, InvoiceReadLimits? limits)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Extensions is null || document.Extensions.Any(x => x is null))
            throw new ArgumentException("Extensions must not be null.", nameof(document));
        if (document.Extensions.Count > 0 && (document.Syntax != InvoiceSyntax.CrossIndustryInvoice || !IsExtendedProfile(document.CustomizationId)))
            throw new ArgumentException("Structured extensions require the CII EXTENDED profile.", nameof(document));
        if (document.IsTest is not null && document.Syntax != InvoiceSyntax.CrossIndustryInvoice)
            throw new ArgumentException("UBL has no modeled equivalent for the CII test indicator.", nameof(document));
        if (document.TaxSubtotals.Any(x => x.HasIndividualTaxPoint && x.TaxPointDateCode is not (null or "3" or "35" or "432")))
            throw new ArgumentException("Unsupported individual tax point date code.", nameof(document));
        if (document.Syntax != InvoiceSyntax.CrossIndustryInvoice &&
            (document.TaxSubtotals.Any(x => x.HasIndividualTaxPoint && (x.TaxPointDate != document.TaxPointDate || x.TaxPointDateCode != document.TaxPointDateCode)) ||
             document.Lines.Any(x => x.HasSeparateGrossPriceBase && (x.GrossPriceBaseQuantity != x.PriceBaseQuantity || x.GrossPriceBaseUnitCode != x.PriceBaseUnitCode))))
            throw new ArgumentException("UBL cannot represent different tax points or gross price bases.", nameof(document));
        ValidateSupportingDocuments(document.SupportingDocuments, limits);
        if (document.AdditionalPayments is null || document.AdditionalPayments.Any(x => x is null))
            throw new ArgumentException("Additional payment instructions must not be null.", nameof(document));
        if ((document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            (document.PaymentAccountIsProprietary || document.DirectDebit?.AccountIsProprietary == true || document.AdditionalPayments.Any(x => x.AccountIsProprietary || x.DebitedAccountIsProprietary)))
            throw new ArgumentException("UBL does not preserve the proprietary-account distinction.", nameof(document));
        if (document.Syntax == InvoiceSyntax.CrossIndustryInvoice && document.CreditorIdentifierParty is not null)
            throw new ArgumentException("CII does not preserve the creditor's UBL party placement.", nameof(document));
        if ((document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && document.ProjectName is not null)
            throw new ArgumentException("UBL does not preserve a separate project name.", nameof(document));
        if (document.InvoicedObjectScheme is not null && document.InvoicedObjectId is null)
            throw new ArgumentException("An invoiced object scheme requires an identifier.", nameof(document));
        if (document.Lines.Any(line => line.InvoicedObjectScheme is not null && line.InvoicedObjectId is null))
            throw new ArgumentException("A line invoiced object scheme requires an identifier.", nameof(document));
        foreach (var line in document.Lines)
        {
            if (line.Quantity is null && line.UnitCode is not null)
                throw new ArgumentException("A line unit code requires a quantity.", nameof(document));
            if (line.PriceBaseQuantity is null && line.PriceBaseUnitCode is not null)
                throw new ArgumentException("A price base unit requires a price base quantity.", nameof(document));
            if (line.StandardItemId is null && line.StandardItemScheme is not null)
                throw new ArgumentException("A standard item scheme requires an identifier.", nameof(document));
            if (line.TaxCategoryCode is null && (line.TaxPercent is not null || line.TaxSchemeCode is not null))
                throw new ArgumentException("Line tax rate and scheme require a tax category.", nameof(document));
        }
        foreach (var party in new[] { document.Seller, document.Buyer }.OfType<InvoiceParty>())
        {
            if (party.AdditionalIdentifiers is null || party.AdditionalIdentifiers.Any(x => x is null || x.Value is null || x.Scheme == "SEPA"))
                throw new ArgumentException("Additional party identifiers require values and may not use the SEPA creditor scheme.", nameof(document));
            if (party.AdditionalIdentifiers.Any(x => x.Scheme is null) && party.PartyLocalId is null ||
                party.AdditionalIdentifiers.Any(x => x.Scheme is not null) && party.PartyGlobalId is null)
                throw new ArgumentException("Additional identifiers require the first identifier of the same kind.", nameof(document));
            if (party.TaxRegistrationId is null && party.TaxRegistrationScheme is not null)
                throw new ArgumentException("A tax registration scheme requires an identifier.", nameof(document));
            if (party.TaxRegistrationScheme == "VAT")
                throw new ArgumentException("The non-VAT registration must not use the VAT tax scheme.", nameof(document));
            if (document.Syntax == InvoiceSyntax.CrossIndustryInvoice && party.TaxRegistrationScheme is not (null or "FC"))
                throw new ArgumentException("CII tax registration scheme must be FC.", nameof(document));
            if (party.EndpointId is null && party.EndpointScheme is not null || party.CompanyId is null && party.CompanyScheme is not null || party.PartyGlobalId is null && party.PartyGlobalScheme is not null)
                throw new ArgumentException("A party identifier scheme requires its identifier.", nameof(document));
        }
        if (document.Payee is { } payee && (payee.Id is null && payee.IdScheme is not null || payee.LegalRegistrationId is null && payee.LegalRegistrationScheme is not null))
            throw new ArgumentException("A payee identifier scheme requires its identifier.", nameof(document));
        if (document.Delivery is { LocationId: null, LocationScheme: not null })
            throw new ArgumentException("A delivery location scheme requires an identifier.", nameof(document));
        if (document.PaymentAccountIsProprietary && document.Payment?.AccountId is null)
            throw new ArgumentException("A proprietary-account flag requires an account identifier.", nameof(document));
        if (document.DirectDebit is { AccountIsProprietary: true, DebitedAccountId: null })
            throw new ArgumentException("A proprietary debit-account flag requires an account identifier.", nameof(document));
        if ((document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && document.Lines.Any(line => line.GrossUnitPrice is not null && line.PriceDiscountAmount is null))
            throw new ArgumentException("A UBL price allowance requires a discount amount to carry the gross price.", nameof(document));
        if (document.TaxPointDateCode is not (null or "3" or "35" or "432"))
            throw new ArgumentException("Unsupported tax point date code.", nameof(document));
        if (document.Syntax == InvoiceSyntax.CrossIndustryInvoice && (document.TaxPointDate is not null || document.TaxPointDateCode is not null) && document.TaxSubtotals.Count == 0)
            throw new ArgumentException("CII tax point data requires a tax subtotal.", nameof(document));
        if (document.AdditionalPayments.Count > 0 && document.Payment is null && document.PaymentAccountName is null && document.PaymentMeansText is null && document.PaymentCard is null && document.DirectDebit?.DebitedAccountId is null && !(document.Syntax == InvoiceSyntax.UblCreditNote && document.DueDate is not null))
            throw new ArgumentException("Additional payment instructions require a first modeled payment instruction.", nameof(document));
        if (document.AdditionalInvoiceReferences is null || document.AdditionalInvoiceReferences.Any(x => x is null))
            throw new ArgumentException("Additional invoice references must not be null.", nameof(document));
        if (document.AdditionalNotes is null || document.AdditionalNotes.Any(x => x is null))
            throw new ArgumentException("Additional notes must not be null.", nameof(document));
        if (document.AdditionalNoteSubjectCodes is null || (document.AdditionalNoteSubjectCodes.Count != 0 && document.AdditionalNoteSubjectCodes.Count != document.AdditionalNotes.Count))
            throw new ArgumentException("Additional note subject codes must be empty or aligned with additional notes.", nameof(document));
        if (document.Note is null && document.NoteSubjectCode is not null)
            throw new ArgumentException("A note subject code requires a note.", nameof(document));
        foreach (var code in new[] { document.NoteSubjectCode }.Concat(document.AdditionalNoteSubjectCodes))
            if (code is not null && (code.Length != 3 || !code.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9')))
                throw new ArgumentException("A note subject code must consist of three uppercase ASCII letters or digits.", nameof(document));
        if (document.AdditionalNotes.Count != 0 && document.Note is null)
            throw new ArgumentException("Additional notes require a first header note.", nameof(document));
        if (document.AdditionalInvoiceReferences.Count != 0 && document.ReferencedInvoiceId is null && document.ReferencedInvoiceDate is null)
            throw new ArgumentException("Additional invoice references require a first preceding invoice reference.", nameof(document));
        if (document.TaxAccountingAmount is not null && (string.IsNullOrWhiteSpace(document.TaxAccountingCurrencyCode) || document.Totals is null ||
            string.Equals(document.TaxAccountingCurrencyCode, document.CurrencyCode, StringComparison.Ordinal)))
            throw new ArgumentException("Tax accounting amount requires a distinct accounting currency and invoice totals.", nameof(document));
        var root = document.Syntax switch
        {
            InvoiceSyntax.UblInvoice => WriteUbl(document, InvoiceNs, "Invoice"),
            InvoiceSyntax.UblCreditNote => WriteUbl(document, CreditNoteNs, "CreditNote"),
            InvoiceSyntax.CrossIndustryInvoice => WriteCii(document),
            _ => throw new ArgumentOutOfRangeException(nameof(document), "Unsupported invoice syntax.")
        };
        if (document.Extensions.Count > 0)
            ApplyCiiExtensions(root, document.Extensions);
        var output = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        if (limits is null) return System.Text.Encoding.UTF8.GetBytes(output.ToString(SaveOptions.DisableFormatting));
        using var stream = new BoundedInvoiceOutput(limits.MaxBytes);
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false), OmitXmlDeclaration = true, CloseOutput = false }))
            output.Save(writer);
        return stream.ToArray();
    }

    private sealed class BoundedInvoiceOutput(int maximum) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > maximum - Length) throw new InvalidDataException("Invoice XML exceeds the output byte limit.");
            base.Write(buffer, offset, count);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > maximum - Length) throw new InvalidDataException("Invoice XML exceeds the output byte limit.");
            base.Write(buffer);
        }
        public override void WriteByte(byte value)
        {
            if (Length >= maximum) throw new InvalidDataException("Invoice XML exceeds the output byte limit.");
            base.WriteByte(value);
        }
    }

    private static string? EncodeLegacyNote(string? content, string? subject) => content is null ? null : subject is null ? content : "#" + subject + "#" + content;

}
