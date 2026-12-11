// Converts a supported ordinary UBL/CII invoice into a selected flow 10.1 document.
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated reporting context for an ordinary source invoice.</summary>
public sealed record FrenchOrdinaryInvoiceReporting15Context(FrenchReporting15Envelope Envelope,
    string? SellerIdScheme = null, string? BuyerIdScheme = null,
    IReadOnlyDictionary<string, string>? VatExemptionDescriptions = null);

/// <summary>Outcome of selected invoice-to-flow conversion; it does not establish full reporting conformance.</summary>
public sealed record FrenchOrdinaryInvoiceReporting15Result(bool Complete, FrenchReporting15Document? Document, IReadOnlyList<Issue> Issues);

/// <summary>Builds a selected-field 10.1 report from a supported ordinary invoice and explicit context.</summary>
public static class FrenchOrdinaryInvoiceReporting15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static FrenchOrdinaryInvoiceReporting15Result Create(byte[] xml, FrenchOrdinaryInvoiceReporting15Context? context)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (context?.Envelope is null) return Incomplete("Reporting envelope context is required.");
        if (xml.Length > new XmlInputLimits().MaxBytes) return Incomplete("The invoice exceeds the input limit.");
        var snapshot = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(snapshot);
            var parsed = InvoiceXml.Read(snapshot);
            if (!parsed.Succeeded || parsed.Document is null || parsed.UnsupportedPaths.Count != 0 || parsed.Document.Extensions.Count != 0)
                return Incomplete("Invoice fields could not be read without ambiguity or unsupported source content.");
            var invoice = parsed.Document;
            if (invoice.ProcessId is null || invoice.ProcessId is "S8" or "B8" or "M8" or "S9" or "B9" or "M9")
                return Incomplete("An ordinary invoice framework is required; grouped invoices require their dedicated mapping.");
            if (invoice.AdditionalInvoiceReferences.Count != 0 || invoice.Lines.Count is 0 or > 10_000 ||
                (invoice.AdditionalNoteSubjectCodes.Count != 0 && invoice.AdditionalNotes.Count != invoice.AdditionalNoteSubjectCodes.Count))
                return Incomplete("Invoice references, notes or lines cannot be mapped unambiguously.");
            var seller = Party(invoice.Seller, context.SellerIdScheme);
            var buyer = Party(invoice.Buyer, context.BuyerIdScheme);
            var rawLines = root.Name == Cii + "CrossIndustryInvoice"
                ? root.Element(Cii + "SupplyChainTradeTransaction")?.Elements(Ram + "IncludedSupplyChainTradeLineItem").ToArray() ?? []
                : root.Elements(invoice.Syntax == InvoiceSyntax.UblCreditNote ? Cac + "CreditNoteLine" : Cac + "InvoiceLine").ToArray();
            if (rawLines.Length != invoice.Lines.Count) return Incomplete("The invoice lines cannot be associated unambiguously.");
            var details = new List<FrenchReportingDetail15>();
            for (var index = 0; index < invoice.Lines.Count; index++)
            {
                var line = invoice.Lines[index];
                if (line.UnitPrice is null || line.NetAmount is null || line.Id is null || line.HasSeparateGrossPriceBase &&
                    (line.GrossPriceBaseQuantity != line.PriceBaseQuantity || line.GrossPriceBaseUnitCode != line.PriceBaseUnitCode))
                    return Incomplete("A line price, amount or price base is missing or ambiguous.");
                var (charges, allowances) = PriceAdjustments(rawLines[index], root.Name == Cii + "CrossIndustryInvoice");
                var lineCharges = new List<decimal>(); var lineAllowances = new List<decimal>();
                foreach (var adjustment in line.Adjustments ?? [])
                {
                    if (adjustment.IsCharge is null || adjustment.Amount is null) return Incomplete("A line adjustment is incomplete.");
                    (adjustment.IsCharge.Value ? lineCharges : lineAllowances).Add(adjustment.Amount.Value);
                }
                var notes = LineNotes(rawLines[index], root.Name == Cii + "CrossIndustryInvoice");
                details.Add(new FrenchReportingDetail15(line.Id, seller.Id, invoice.Id ?? "", line.UnitPrice.Value, line.NetAmount.Value, charges, allowances)
                {
                    Quantity = line.Quantity, QuantityUnit = line.UnitCode, Description = line.Description,
                    PriceBaseQuantity = line.PriceBaseQuantity, PriceBaseUnit = line.PriceBaseUnitCode, GrossUnitPrice = line.GrossUnitPrice,
                    BillingPeriodStart = line.PeriodStart, BillingPeriodEnd = line.PeriodEnd, Notes = notes,
                    LineCharges = lineCharges, LineAllowances = lineAllowances
                });
            }
            var adjustments = new List<FrenchReportingAdjustment15>();
            foreach (var adjustment in invoice.Adjustments)
            {
                if (adjustment.IsCharge is null || adjustment.Amount is null || adjustment.TaxCategoryCode is null || adjustment.TaxSchemeCode != "VAT")
                    return Incomplete("A document adjustment lacks its VAT category or amount.");
                adjustments.Add(new(adjustment.IsCharge.Value, adjustment.Amount.Value, adjustment.TaxCategoryCode, adjustment.TaxPercent));
            }
            var notesHeader = new List<FrenchReportingNote>();
            if (invoice.Note is not null) notesHeader.Add(DecodeNote(invoice.Note, invoice.NoteSubjectCode, invoice.Syntax != InvoiceSyntax.CrossIndustryInvoice));
            for (var i = 0; i < invoice.AdditionalNotes.Count; i++) notesHeader.Add(DecodeNote(invoice.AdditionalNotes[i], invoice.AdditionalNoteSubjectCodes.Count == 0 ? null : invoice.AdditionalNoteSubjectCodes[i], invoice.Syntax != InvoiceSyntax.CrossIndustryInvoice));
            if (invoice.Id is null || invoice.TypeCode is null || invoice.Totals?.TaxExclusiveAmount is null || invoice.Totals.TaxAmount is null || invoice.Totals.TaxInclusiveAmount is null)
                return Incomplete("Invoice identity, type or totals are missing.");
            var delivery = invoice.Delivery;
            if (invoice.TaxRepresentative is not null) return Incomplete("The source tax representative scheme requires explicit mapping.");
            if (delivery?.Address?.ThirdAddressLine is not null) return Incomplete("The third delivery address line cannot be represented in this report.");
            var view = new FrenchReportingView15(invoice.Id, invoice.TypeCode, invoice.ProcessId, seller, buyer, invoice.TaxPointDateCode,
                invoice.Totals.TaxAmount.Value, invoice.TaxAccountingAmount, invoice.Totals.TaxExclusiveAmount.Value, invoice.Totals.TaxInclusiveAmount.Value,
                invoice.ReferencedInvoiceId, invoice.ReferencedInvoiceDate, details, FrenchInvoice15VatExemptionMapping.ReadBreakdowns(snapshot))
            {
                IssueDate = invoice.IssueDate, DueDate = invoice.DueDate, InvoiceCurrency = invoice.CurrencyCode,
                AccountingCurrency = invoice.TaxAccountingCurrencyCode, SourceSyntax = "UBL", Notes = notesHeader,
                ContractReference = invoice.ContractReference, BillingPeriodStart = invoice.PeriodStart, BillingPeriodEnd = invoice.PeriodEnd,
                DocumentAdjustments = adjustments, VatExemptionDescriptions = context.VatExemptionDescriptions,
                Delivery = delivery is null && invoice.DeliveryDate is null ? null : new FrenchReportingDelivery15(null, null, null, invoice.DeliveryDate,
                    delivery?.Address?.Street, delivery?.Address?.AdditionalStreet, delivery?.Address?.City, delivery?.Address?.PostalCode, delivery?.Address?.CountryCode)
                    { CountrySubdivision = delivery?.Address?.Region }
            };
            var document = FrenchReporting15DocumentBuilder.Create(context.Envelope, [view]);
            return new(true, document, []);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            return Incomplete("The source invoice or supplied reporting context could not be mapped: " + ex.Message);
        }
    }

    private static FrenchReportingNote DecodeNote(string content, string? subject, bool ubl)
    {
        if ((ubl || subject is not null) && content.Length >= 5 && content[0] == '#' && content[4] == '#' && content.AsSpan(1, 3).ToString().All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9'))
        {
            var prefix = content.Substring(1, 3);
            if (subject is not null && subject != prefix) throw new InvalidDataException("The note subject is ambiguous.");
            return new(prefix, content[5..]);
        }
        return new(subject, content);
    }

    private static IReadOnlyList<FrenchReportingNote> LineNotes(XElement line, bool cii)
    {
        var notes = new List<FrenchReportingNote>();
        if (cii)
        {
            foreach (var note in line.Elements(Ram + "AssociatedDocumentLineDocument").SelectMany(d => d.Elements(Ram + "IncludedNote")))
            {
                var contents = note.Elements(Ram + "Content").Take(2).ToArray();
                var subjects = note.Elements(Ram + "SubjectCode").Take(2).ToArray();
                if (contents.Length != 1 || subjects.Length > 1 || contents[0].HasElements || subjects.Any(x => x.HasElements))
                    throw new InvalidDataException("A line note is ambiguous.");
                notes.Add(new FrenchReportingNote(subjects.SingleOrDefault()?.Value, contents[0].Value));
            }
        }
        else foreach (var note in line.Elements(Cbc + "Note"))
        {
            if (note.HasElements) throw new InvalidDataException("A line note is ambiguous.");
            notes.Add(DecodeNote(note.Value, null, true));
        }
        return notes.AsReadOnly();
    }

    private static FrenchReportingParty15 Party(InvoiceParty? party, string? suppliedScheme)
    {
        if (party is null || string.IsNullOrWhiteSpace(party.CompanyId) || string.IsNullOrWhiteSpace(party.Name))
            throw new InvalidDataException("A party name and legal identifier are required.");
        if (party.CompanyScheme is not null && suppliedScheme is not null && party.CompanyScheme != suppliedScheme)
            throw new InvalidDataException("A supplied party scheme conflicts with the invoice.");
        var scheme = party.CompanyScheme ?? suppliedScheme;
        if (!FrenchReporting15Mapping.IsValidReportingPartyIdentifier(scheme, party.CompanyId))
            throw new InvalidDataException("A supported party identifier scheme is required for the exact source identifier.");
        return new(party.CompanyId, party.Name) { IdScheme = scheme, Country = party.CountryCode, PostCode = party.PostalCode, VatId = party.VatId };
    }

    private static (IReadOnlyList<decimal> Charges, IReadOnlyList<decimal> Allowances) PriceAdjustments(XElement line, bool cii)
    {
        var charges = new List<decimal>(); var allowances = new List<decimal>();
        var adjustments = cii
            ? line.Element(Ram + "SpecifiedLineTradeAgreement")?.Element(Ram + "GrossPriceProductTradePrice")?.Elements(Ram + "AppliedTradeAllowanceCharge") ?? []
            : line.Element(Cac + "Price")?.Elements(Cac + "AllowanceCharge") ?? [];
        foreach (var adjustment in adjustments)
        {
            var indicator = cii ? (string?)adjustment.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator") : (string?)adjustment.Element(Cbc + "ChargeIndicator");
            var amount = cii ? (string?)adjustment.Element(Ram + "ActualAmount") : (string?)adjustment.Element(Cbc + "Amount");
            if (indicator is not ("true" or "false" or "1" or "0") || !decimal.TryParse(amount, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("A price adjustment is missing or invalid.");
            (indicator is "true" or "1" ? charges : allowances).Add(value);
        }
        return (charges.AsReadOnly(), allowances.AsReadOnly());
    }

    private static FrenchOrdinaryInvoiceReporting15Result Incomplete(string message) =>
        new(false, null, [new Issue("france-invoice-reporting-1.5", "information", message)]);
}
