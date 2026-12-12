// Converts a supported ordinary UBL/CII invoice into a selected flow 10.1 document.
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller-authenticated reporting context for an ordinary source invoice.</summary>
public sealed record FrenchOrdinaryInvoiceReporting15Context(FrenchReporting15Envelope Envelope,
    string? SellerIdScheme = null, string? BuyerIdScheme = null,
    IReadOnlyDictionary<string, string>? VatExemptionDescriptions = null)
{
    /// <summary>Authenticated service and debit-election facts bound to the exact source invoice.</summary>
    public FrenchInvoice15Flow1VatContext? VatOnDebits { get; init; }
    /// <summary>Caller-supplied dates used only for the respective selected schema's applicability interval.</summary>
    public DateOnly? SourceSchemaAssessmentDate { get; init; }
    public DateOnly? TargetSchemaAssessmentDate { get; init; }
}

/// <summary>Outcome of selected invoice-to-flow conversion; it does not establish full reporting conformance.</summary>
public sealed record FrenchOrdinaryInvoiceReporting15Result(bool Complete, FrenchReporting15Document? Document, IReadOnlyList<Issue> Issues)
{
    public bool SourceSchemaChecked { get; init; }
    public string? SourceSchemaDescriptorSha256 { get; init; }
}

/// <summary>Builds a selected-field 10.1 report from a supported ordinary invoice and explicit context.</summary>
public static class FrenchOrdinaryInvoiceReporting15
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
    private static readonly XNamespace Qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    public static FrenchOrdinaryInvoiceReporting15Result Create(byte[] xml, FrenchOrdinaryInvoiceReporting15Context? context) =>
        Create(xml, context, null, null);

    /// <summary>Checks caller-selected source and output schemas against the exact captured input and output.</summary>
    public static FrenchOrdinaryInvoiceReporting15Result Create(byte[] xml, FrenchOrdinaryInvoiceReporting15Context? context,
        FrenchExchangeSchemaValidator? sourceSchema, FrenchExchangeSchemaValidator? targetSchema)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (context?.Envelope is null) return Incomplete("Reporting envelope context is required.");
        if (xml.Length > new XmlInputLimits().MaxBytes) return Incomplete("The invoice exceeds the input limit.");
        var snapshot = (byte[])xml.Clone();
        try
        {
            if (sourceSchema is not null)
            {
                var check = sourceSchema.CheckInvoice(snapshot, new XmlInputLimits(), context.SourceSchemaAssessmentDate);
                if (!check.Complete || !check.SchemaConformant)
                    return new(false, null, check.Issues) { SourceSchemaChecked = check.Complete, SourceSchemaDescriptorSha256 = sourceSchema.DescriptorSha256 };
            }
            var root = PrepareReportingLines(snapshot);
            ValidateCiiVatDueCodes(root);
            NormalizeUblDatesForReporting(root);
            NormalizeCiiDatesForReporting(root);
            // The general reader models only price allowances. Validate the
            // reporting-specific representation first, then adapt charge
            // indicators in a private reader copy; the original remains the
            // source of the signed reporting amount.
            var readerRoot = new XElement(root);
            PrepareCiiVatBreakdownCurrenciesForReader(readerRoot);
            CheckUblVatBreakdownCategories(readerRoot);
            PreparePriceAdjustmentsForReader(readerRoot);
            var selectedInput = FrenchReporting15DocumentBuilder.SerializeBounded(readerRoot, new XmlInputLimits());
            var parsed = InvoiceXml.Read(selectedInput);
            if (!parsed.Succeeded || parsed.Document is null)
                return Incomplete("Invoice fields could not be read without ambiguity or unsupported source content.");
            var invoice = parsed.Document;
            var projectionIssues = ReportingProjectionIssues(invoice).ToList();
            FrenchReportingParty15? seller = null, buyer = null;
            void AddIssue(Issue issue)
            {
                if (projectionIssues.Count >= 1000) projectionIssues[^1] = issue;
                else projectionIssues.Add(issue);
            }
            try { seller = Party(invoice.Seller, context.SellerIdScheme); }
            catch (InvalidDataException ex) { AddIssue(new Issue("france-invoice-reporting-1.5", "information", "Seller identity: " + ex.Message, "BR-FR-MAP-16")); }
            try { buyer = Party(invoice.Buyer, context.BuyerIdScheme); }
            catch (InvalidDataException ex) { AddIssue(new Issue("france-invoice-reporting-1.5", "information", "Buyer identity: " + ex.Message, "BR-FR-MAP-16")); }
            foreach (var issue in FrenchUnsupportedInvoiceFields.Collect(parsed, "france-invoice-reporting-1.5",
                path => IsUblMappedLinePath(path, root) || IsMappedCiiLinePath(path, root) || IsMappedLineNotePath(path, root),
                extension => IsMappedLineExtension(extension) || IsMappedCiiLinePath(extension.SourcePath, root)))
                AddIssue(issue);
            if (projectionIssues.Count != 0)
                return new(false, null, projectionIssues.AsReadOnly()) { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
            if (invoice.ProcessId is null || invoice.ProcessId is "S8" or "B8" or "M8" or "S9" or "B9" or "M9")
                return Incomplete("An ordinary invoice framework is required; grouped invoices require their dedicated mapping.");
            if (invoice.Lines.Count > 10_000 ||
                (invoice.AdditionalNoteSubjectCodes.Count != 0 && invoice.AdditionalNotes.Count != invoice.AdditionalNoteSubjectCodes.Count))
                return Incomplete("Invoice references, notes or lines cannot be mapped unambiguously.");
            var vatDueCode = invoice.TaxPointDateCode;
            if (context.VatOnDebits is { } vatFacts)
            {
                if (!string.Equals(vatFacts.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase) ||
                    (vatFacts.IsServiceSupply != false && vatFacts.SellerOptedVatOnDebits != false &&
                        (vatFacts.IsServiceSupply is null || vatFacts.SellerOptedVatOnDebits is null)))
                    return Incomplete("The VAT-on-debits context is missing or not bound to the source invoice.");
                if (vatFacts.IsServiceSupply == true && vatFacts.SellerOptedVatOnDebits == true)
                {
                    if (vatDueCode is not (null or "3" or "35"))
                        return Incomplete("The source VAT due-date code conflicts with the authenticated VAT-on-debits context.");
                    vatDueCode = "3";
                }
            }
            if (seller is null || buyer is null) return Incomplete("Reporting party identity could not be established.");
            var rawLines = root.Name == Cii + "CrossIndustryInvoice"
                ? root.Element(Cii + "SupplyChainTradeTransaction")?.Elements(Ram + "IncludedSupplyChainTradeLineItem").ToArray() ?? []
                : root.Elements(invoice.Syntax == InvoiceSyntax.UblCreditNote ? Cac + "CreditNoteLine" : Cac + "InvoiceLine").ToArray();
            if (rawLines.Length != invoice.Lines.Count) return Incomplete("The invoice lines cannot be associated unambiguously.");
            var details = new List<FrenchReportingDetail15>();
            for (var index = 0; index < invoice.Lines.Count; index++)
            {
                var line = invoice.Lines[index];
                if (line.UnitPrice is null || line.NetAmount is null || line.Id is null)
                    return Incomplete("A line price, amount or price base is missing or ambiguous.");
                var (charges, allowances) = PriceAdjustments(rawLines[index], root.Name == Cii + "CrossIndustryInvoice", root);
                var lineCharges = new List<decimal>(); var lineAllowances = new List<decimal>();
                foreach (var adjustment in line.Adjustments ?? [])
                {
                    if (adjustment.IsCharge is null || adjustment.Amount is null) return Incomplete("A line adjustment is incomplete.");
                    (adjustment.IsCharge.Value ? lineCharges : lineAllowances).Add(adjustment.Amount.Value);
                }
                var notes = LineNotes(rawLines[index], root.Name == Cii + "CrossIndustryInvoice");
                var (previousId, previousDate) = LineReference(rawLines[index], root.Name == Cii + "CrossIndustryInvoice");
                details.Add(new FrenchReportingDetail15(line.Id, seller.Id, invoice.Id ?? "", line.UnitPrice.Value, line.NetAmount.Value, charges, allowances)
                {
                    Quantity = line.Quantity, QuantityUnit = line.UnitCode, Description = line.Description,
                    PriceBaseQuantity = line.SuppressNetPriceBase ? null : line.PriceBaseQuantity,
                    PriceBaseUnit = line.SuppressNetPriceBase ? null : line.PriceBaseUnitCode, GrossUnitPrice = line.GrossUnitPrice,
                    GrossPriceBaseQuantity = line.HasSeparateGrossPriceBase ? line.GrossPriceBaseQuantity ?? 1m : line.PriceBaseQuantity,
                    GrossPriceBaseUnit = line.HasSeparateGrossPriceBase ? line.GrossPriceBaseUnitCode : line.PriceBaseUnitCode,
                    BillingPeriodStart = line.PeriodStart, BillingPeriodEnd = line.PeriodEnd, Notes = notes,
                    Delivery = LineDelivery(rawLines[index], root.Name == Cii + "CrossIndustryInvoice"),
                    PreviousInvoiceId = previousId, PreviousInvoiceDate = previousDate,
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
            var representative = TaxRepresentative(root, invoice.TaxRepresentative);
            var view = new FrenchReportingView15(invoice.Id, invoice.TypeCode, invoice.ProcessId, seller, buyer, vatDueCode,
                invoice.Totals.TaxAmount.Value, invoice.TaxAccountingAmount, invoice.Totals.TaxExclusiveAmount.Value, invoice.Totals.TaxInclusiveAmount.Value,
                invoice.ReferencedInvoiceId, invoice.ReferencedInvoiceDate, details, FrenchInvoice15VatExemptionMapping.ReadBreakdowns(snapshot))
            {
                AdditionalPreviousInvoiceReferences = invoice.AdditionalInvoiceReferences.Select(reference => new FrenchReportingPriorInvoice15(reference.Id, reference.IssueDate)).ToArray(),
                IssueDate = invoice.IssueDate, DueDate = invoice.DueDate, InvoiceCurrency = invoice.CurrencyCode,
                AccountingCurrency = invoice.TaxAccountingCurrencyCode, SourceSyntax = "UBL", Notes = notesHeader,
                ContractReference = invoice.ContractReference, BillingPeriodStart = invoice.PeriodStart, BillingPeriodEnd = invoice.PeriodEnd,
                DocumentAdjustments = adjustments, VatExemptionDescriptions = context.VatExemptionDescriptions,
                SellerTaxRepresentative = representative,
                Delivery = delivery is null && invoice.DeliveryDate is null ? null : new FrenchReportingDelivery15(delivery?.Name, delivery?.LocationId, delivery?.LocationScheme, invoice.DeliveryDate,
                    delivery?.Address?.Street, delivery?.Address?.AdditionalStreet, delivery?.Address?.City, delivery?.Address?.PostalCode, delivery?.Address?.CountryCode)
                    { CountrySubdivision = delivery?.Address?.Region, ThirdAddressLine = delivery?.Address?.ThirdAddressLine }
            };
            var document = FrenchReporting15DocumentBuilder.Create(context.Envelope, [view]);
            if (targetSchema is not null)
            {
                var targetCheck = targetSchema.CheckReporting(document.Xml, new XmlInputLimits(), context.TargetSchemaAssessmentDate);
                if (!targetCheck.Complete || !targetCheck.SchemaConformant)
                    return new(false, null, targetCheck.Issues) { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
                document = document with { SelectedSchemaChecked = true, SchemaDescriptorSha256 = targetSchema.DescriptorSha256 };
            }
            return new(true, document, []) { SourceSchemaChecked = sourceSchema is not null, SourceSchemaDescriptorSha256 = sourceSchema?.DescriptorSha256 };
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException or ArgumentException or InvalidOperationException)
        {
            return Incomplete("The source invoice or supplied reporting context could not be mapped: " + ex.Message);
        }
    }

    // The general invoice reader accepts calendar dates without offsets. The
    // reporting mapping uses the calendar date written in an XML Schema date.
    private static void NormalizeUblDatesForReporting(XElement root)
    {
        if (root.Name == Cii + "CrossIndustryInvoice") return;
        var names = new HashSet<XName>
        {
            Cbc + "IssueDate", Cbc + "TaxPointDate", Cbc + "DueDate", Cbc + "PaymentDueDate",
            Cbc + "ActualDeliveryDate", Cbc + "StartDate", Cbc + "EndDate"
        };
        foreach (var field in root.Descendants().Where(element => names.Contains(element.Name)))
        {
            if (!FrenchInvoice15DateSupplement.TryReadUblDate(field, out var date))
                throw new InvalidDataException("Invalid UBL date.");
            field.Value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    // The target fields carry calendar dates. Preserve the date written in a
    // native CII date-time while adapting it to the invoice model's 102 form.
    private static void NormalizeCiiDatesForReporting(XElement root)
    {
        if (root.Name != Cii + "CrossIndustryInvoice") return;
        var names = new HashSet<XName>
        {
            Ram + "IssueDateTime", Ram + "DueDateDateTime", Ram + "OccurrenceDateTime",
            Ram + "StartDateTime", Ram + "EndDateTime"
        };
        foreach (var field in root.Descendants(Udt + "DateTime").Where(element => element.Parent is not null && names.Contains(element.Parent.Name)).ToArray())
        {
            var wrapper = field.Parent!;
            if (wrapper.Elements().Count() != 1 || field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                !FrenchInvoice15DateSupplement.TryReadCiiDateTime(field, out var date))
                throw new InvalidDataException("Invalid or ambiguous CII date-time.");
            field.ReplaceWith(new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)));
        }
    }

    // CII repeats BT-8 in VAT breakdowns, while reporting has one TT-24.
    private static void ValidateCiiVatDueCodes(XElement root)
    {
        if (root.Name != Cii + "CrossIndustryInvoice") return;
        var codes = root.Elements(Cii + "SupplyChainTradeTransaction")
            .Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "ApplicableTradeTax")
            .SelectMany(tax => tax.Elements(Ram + "DueDateTypeCode")).ToArray();
        // The reporting due-date field carries the mapped code only, so source
        // attributes cannot be discarded during CII code normalization.
        if (codes.Any(code => code.HasElements || code.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || code.Value is not ("5" or "29" or "72")))
            throw new InvalidDataException("An invoice VAT due-date code or its metadata is invalid or unsupported.");
        if (codes.Select(code => code.Value is "5" or "29" ? "3" : "432").Distinct(StringComparer.Ordinal).Skip(1).Any())
            throw new InvalidDataException("Invoice VAT due-date codes cannot be mapped to a single reporting value.");
    }

    // MAP-24 excludes INFORMATION lines while preserving detail and untyped lines.
    private static XElement PrepareReportingLines(byte[] snapshot)
    {
        var root = FrenchBoundedXml.Load(snapshot);
        var cii = root.Name == Cii + "CrossIndustryInvoice";
        var ubl = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
            root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
        if (!cii && !ubl) throw new InvalidDataException("A UBL or CII invoice is required.");
        var transactions = cii ? root.Elements(Cii + "SupplyChainTradeTransaction").Take(2).ToArray() : [];
        if (cii && transactions.Length != 1) throw new InvalidDataException("The source transaction is ambiguous.");
        FrenchCorrection15Supplement.ValidateGroupInputs(root, transactions.SingleOrDefault(), cii);
        var mapped = French15ExtendedReader.Read(snapshot).Lines;
        var lines = cii ? transactions[0].Elements(Ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray() :
            root.Elements(root.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine").Take(10001).ToArray();
        if (lines.Length > 10000 || lines.Length != mapped.Count) throw new InvalidDataException("The source lines are ambiguous.");
        for (var index = 0; index < lines.Length; index++)
        {
            var item = mapped[index];
            if (item.LineSubtype == "INFORMATION") { lines[index].Remove(); continue; }
            if (item.LineSubtype is not (null or "DETAIL") || !string.IsNullOrWhiteSpace(item.ParentLineId))
                throw new InvalidDataException("Grouped source lines require the grouped reporting path.");
            if (cii)
            {
                var documents = lines[index].Elements(Ram + "AssociatedDocumentLineDocument").Take(2).ToArray();
                if (documents.Length > 1) throw new InvalidDataException("A source line document is ambiguous.");
                documents.SingleOrDefault()?.Elements(Ram + "LineStatusReasonCode").Remove();
            }
            else
            {
                foreach (var billing in lines[index].Elements(Cac + "BillingReference").ToArray())
                {
                    var refs = billing.Elements(Cac + "InvoiceDocumentReference").Take(2).ToArray();
                    if (refs.Length != 1) continue;
                    if (!refs[0].Elements(Cbc + "DocumentStatusCode").Any()) continue;
                    if (billing.Elements().Any(e => e.Name != Cac + "InvoiceDocumentReference") ||
                        refs[0].Elements().Any(e => e.Name != Cbc + "ID" && e.Name != Cbc + "DocumentStatusCode"))
                        throw new InvalidDataException("A line subtype reference contains additional fields.");
                    billing.Remove();
                }
            }
        }
        return root;
    }

    private static bool IsMappedLineExtension(InvoiceExtension extension) => extension.Attribute is null &&
        extension.Node?.NamespaceUri == Ram.NamespaceName && extension.ParentPath.Contains("/IncludedSupplyChainTradeLineItem", StringComparison.Ordinal) &&
        ((extension.Node.LocalName == "ShipToTradeParty" && extension.ParentPath.EndsWith("/SpecifiedLineTradeDelivery", StringComparison.Ordinal)) ||
         (extension.Node.LocalName == "InvoiceReferencedDocument" && extension.ParentPath.EndsWith("/SpecifiedLineTradeSettlement", StringComparison.Ordinal)) ||
         (extension.Node.LocalName == "IncludedNote" && extension.ParentPath.EndsWith("/AssociatedDocumentLineDocument", StringComparison.Ordinal)));

    // These CII subtrees are read from the original XML and validated in full by
    // LineDelivery, LineReference and LineNotes before a report is emitted.
    private static bool IsMappedCiiLinePath(string path, XElement root) => root.Name == Cii + "CrossIndustryInvoice" &&
        System.Text.RegularExpressions.Regex.IsMatch(path,
            @"^/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem(\[\d+\])?/(SpecifiedLineTradeDelivery/ShipToTradeParty|SpecifiedLineTradeSettlement/InvoiceReferencedDocument|AssociatedDocumentLineDocument/IncludedNote)(\[\d+\])?(/| \(|$)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static bool IsUblMappedLinePath(string path, XElement root) => root.Name.NamespaceName.StartsWith("urn:oasis:names:specification:ubl:schema:xsd:", StringComparison.Ordinal) &&
        System.Text.RegularExpressions.Regex.IsMatch(path, @"^/(Invoice|CreditNote)/(InvoiceLine|CreditNoteLine)(\[\d+\])?/(Delivery|BillingReference)(\[\d+\])?(/|$)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Only reader diagnostics for line-note occurrences and text trimming are
    // waived; LineNotes validates and maps the original XML in full.
    private static bool IsMappedLineNotePath(string path, XElement root)
    {
        var pattern = root.Name == Cii + "CrossIndustryInvoice"
            ? @"^/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem(\[\d+\])?/AssociatedDocumentLineDocument/IncludedNote(\[\d+\])?/Content \(leading or trailing whitespace would be removed\)$"
            : @"^/(Invoice|CreditNote)/(InvoiceLine|CreditNoteLine)(\[\d+\])?/Note(\[\d+\])?( \(additional occurrence\)| \(leading or trailing whitespace would be removed\))?$";
        return System.Text.RegularExpressions.Regex.IsMatch(path, pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    private static (string? Id, DateOnly? Date) LineReference(XElement line, bool cii)
    {
        XElement? reference;
        if (cii)
        {
            var settlement = One(line, Ram + "SpecifiedLineTradeSettlement");
            reference = One(settlement, Ram + "InvoiceReferencedDocument");
            if (reference is null) return (null, null);
            EnsureOnly(reference, [Ram + "IssuerAssignedID", Ram + "FormattedIssueDateTime"]);
            var id = Simple(reference, Ram + "IssuerAssignedID");
            var dateContainer = One(reference, Ram + "FormattedIssueDateTime");
            if (dateContainer is null) return (id, null);
            EnsureOnly(dateContainer, [Qdt + "DateTimeString"]);
            var date = One(dateContainer, Qdt + "DateTimeString");
            if (date is null || date.HasElements || (string?)date.Attribute("format") != "102" ||
                date.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "format") ||
                !DateOnly.TryParseExact(date.Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                throw new InvalidDataException("Invalid line reference date.");
            return (id, parsed);
        }
        var billing = One(line, Cac + "BillingReference");
        if (billing is null) return (null, null);
        EnsureOnly(billing, [Cac + "InvoiceDocumentReference"]);
        reference = One(billing, Cac + "InvoiceDocumentReference") ?? throw new InvalidDataException("A line invoice reference is missing.");
        EnsureOnly(reference, [Cbc + "ID", Cbc + "IssueDate"]);
        var invoiceId = Simple(reference, Cbc + "ID");
        var dateField = One(reference, Cbc + "IssueDate");
        if (dateField is null) return (invoiceId, null);
        if (dateField.Attributes().Any(a => !a.IsNamespaceDeclaration) || !FrenchInvoice15DateSupplement.TryReadUblDate(dateField, out var dateValue))
            throw new InvalidDataException("Invalid line reference date.");
        return (invoiceId, dateValue);
    }

    internal static FrenchReportingDelivery15? LineDelivery(XElement line, bool cii)
    {
        if (!cii)
        {
            var delivery = One(line, Cac + "Delivery");
            if (delivery is null) return null;
            EnsureOnly(delivery, [Cac + "DeliveryParty", Cac + "DeliveryLocation"]);
            var ublParty = One(delivery, Cac + "DeliveryParty");
            if (ublParty is not null) EnsureOnly(ublParty, [Cac + "PartyName"]);
            var partyName = One(ublParty, Cac + "PartyName");
            if (partyName is not null) EnsureOnly(partyName, [Cbc + "Name"]);
            var location = One(delivery, Cac + "DeliveryLocation");
            if (location is not null) EnsureOnly(location, [Cbc + "ID", Cac + "Address"]);
            var ublGlobal = One(location, Cbc + "ID");
            if (ublGlobal is not null && (ublGlobal.HasElements || ublGlobal.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "schemeID")))
                throw new InvalidDataException("Unsupported line location identifier.");
            var ublAddress = One(location, Cac + "Address");
            if (ublAddress is not null) EnsureOnly(ublAddress, [Cbc + "StreetName", Cbc + "AdditionalStreetName", Cbc + "CityName", Cbc + "PostalZone", Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country"]);
            var addressLine = One(ublAddress, Cac + "AddressLine");
            if (addressLine is not null) EnsureOnly(addressLine, [Cbc + "Line"]);
            var country = One(ublAddress, Cac + "Country");
            if (country is not null) EnsureOnly(country, [Cbc + "IdentificationCode"]);
            var mapped = new FrenchReportingDelivery15(Simple(partyName, Cbc + "Name"), ublGlobal?.Value, (string?)ublGlobal?.Attribute("schemeID"), null, Simple(ublAddress, Cbc + "StreetName"),
                Simple(ublAddress, Cbc + "AdditionalStreetName"), Simple(ublAddress, Cbc + "CityName"), Simple(ublAddress, Cbc + "PostalZone"), Simple(country, Cbc + "IdentificationCode"))
                { CountrySubdivision = Simple(ublAddress, Cbc + "CountrySubentity"), ThirdAddressLine = Simple(addressLine, Cbc + "Line") };
            return mapped.IsEmpty ? null : mapped;
        }
        var deliveries = line.Elements(Ram + "SpecifiedLineTradeDelivery").Take(2).ToArray();
        if (deliveries.Length > 1) throw new InvalidDataException("Ambiguous line delivery.");
        var parties = deliveries.SelectMany(d => d.Elements(Ram + "ShipToTradeParty")).Take(2).ToArray();
        if (parties.Length == 0) return null;
        if (parties.Length != 1) throw new InvalidDataException("Ambiguous line delivery party.");
        var party = parties[0];
        EnsureOnly(party, [Ram + "Name", Ram + "GlobalID", Ram + "PostalTradeAddress"]);
        var name = Simple(party, Ram + "Name");
        var global = One(party, Ram + "GlobalID");
        if (global is not null && (global.HasElements || global.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "schemeID")))
            throw new InvalidDataException("Unsupported line location identifier.");
        var address = One(party, Ram + "PostalTradeAddress");
        if (address is not null) EnsureOnly(address, [Ram + "PostcodeCode", Ram + "LineOne", Ram + "LineTwo", Ram + "LineThree", Ram + "CityName", Ram + "CountryID", Ram + "CountrySubDivisionName"]);
        var result = new FrenchReportingDelivery15(name, global?.Value, (string?)global?.Attribute("schemeID"), null, Simple(address, Ram + "LineOne"), Simple(address, Ram + "LineTwo"),
            Simple(address, Ram + "CityName"), Simple(address, Ram + "PostcodeCode"), Simple(address, Ram + "CountryID"))
        { CountrySubdivision = Simple(address, Ram + "CountrySubDivisionName"), ThirdAddressLine = Simple(address, Ram + "LineThree") };
        return result.IsEmpty ? null : result;
    }

    private static void EnsureOnly(XElement parent, XName[] allowed)
    {
        if (parent.Attributes().Any(a => !a.IsNamespaceDeclaration) || parent.Elements().Any(e => !allowed.Contains(e.Name)) ||
            parent.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
            throw new InvalidDataException("Unsupported line delivery content.");
        foreach (var name in allowed) if (parent.Elements(name).Skip(1).Any()) throw new InvalidDataException("Ambiguous line delivery field.");
    }

    private static XElement? One(XElement? parent, XName name)
    {
        var items = parent?.Elements(name).Take(2).ToArray() ?? [];
        if (items.Length > 1) throw new InvalidDataException("Ambiguous line delivery field.");
        return items.SingleOrDefault();
    }
    private static string? Simple(XElement? parent, XName name)
    {
        var value = One(parent, name);
        if (value is not null && (value.HasElements || value.Attributes().Any(a => !a.IsNamespaceDeclaration)))
            throw new InvalidDataException("Unsupported line delivery field.");
        return value?.Value;
    }

    private static FrenchReportingTaxRepresentative15? TaxRepresentative(XElement root, InvoiceTaxRepresentative? representative)
    {
        if (representative is null) return null;
        if (string.IsNullOrWhiteSpace(representative.VatId)) throw new InvalidDataException("The tax representative VAT identifier is missing.");
        if (root.Name == Cii + "CrossIndustryInvoice")
        {
            var ids = root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeAgreement")
                .Elements(Ram + "SellerTaxRepresentativeTradeParty").Elements(Ram + "SpecifiedTaxRegistration").Elements(Ram + "ID")
                .Where(id => (string?)id.Attribute("schemeID") == "VA").Take(2).ToArray();
            if (ids.Length != 1 || ids[0].HasElements || ids[0].Value != representative.VatId)
                throw new InvalidDataException("The tax representative VAT scheme or identifier is ambiguous.");
            return new(representative.VatId, "VA");
        }
        var registrations = root.Elements(Cac + "TaxRepresentativeParty").Elements(Cac + "PartyTaxScheme")
            .Where(s => s.Elements(Cac + "TaxScheme").Elements(Cbc + "ID").Any(id => id.Value == "VAT")).Take(2).ToArray();
        var ublIds = registrations.SelectMany(r => r.Elements(Cbc + "CompanyID")).Take(2).ToArray();
        if (registrations.Length != 1 || ublIds.Length != 1 || ublIds[0].HasElements || ublIds[0].Value != representative.VatId)
            throw new InvalidDataException("The tax representative VAT scheme or identifier is ambiguous.");
        return new(representative.VatId, "VAT");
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
                if (notes.Count >= 10000) throw new InvalidDataException("Too many reporting line notes.");
                EnsureOnly(note, [Ram + "Content", Ram + "SubjectCode"]);
                var contents = note.Elements(Ram + "Content").Take(2).ToArray();
                var subjects = note.Elements(Ram + "SubjectCode").Take(2).ToArray();
                if (contents.Length != 1 || subjects.Length > 1 || contents[0].HasElements || contents[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                    subjects.Any(x => x.HasElements || x.Attributes().Any(a => !a.IsNamespaceDeclaration)))
                    throw new InvalidDataException("A line note is ambiguous.");
                notes.Add(new FrenchReportingNote(subjects.SingleOrDefault()?.Value, contents[0].Value));
            }
        }
        else foreach (var note in line.Elements(Cbc + "Note"))
        {
            if (notes.Count >= 10000 || note.HasElements || note.Attributes().Any(a => !a.IsNamespaceDeclaration)) throw new InvalidDataException("A line note is ambiguous or unsupported.");
            notes.Add(DecodeNote(note.Value, null, true));
        }
        return notes.AsReadOnly();
    }

    private static FrenchReportingParty15 Party(InvoiceParty? party, string? suppliedScheme)
    {
        if (party is null || string.IsNullOrWhiteSpace(party.Name))
            throw new InvalidDataException("A party name is required.");
        // The EU VAT and outside-EU report identifiers are derived from VAT or
        // country/name, not from the source legal-identifier field.
        if (party.CompanyScheme is not null && suppliedScheme is ("0002" or "0228" or "0229") && party.CompanyScheme != suppliedScheme)
            throw new InvalidDataException("A supplied party scheme conflicts with the source legal identifier.");
        var scheme = suppliedScheme ?? party.CompanyScheme;
        var identifier = FrenchReporting15Mapping.MapReportingPartyIdentifier(scheme, party.CompanyId, party.VatId, party.CountryCode, party.PostalCode, party.Name);
        return new(identifier, party.Name) { IdScheme = scheme, Country = party.CountryCode, PostCode = party.PostalCode, VatId = party.VatId };
    }

    // These source fields are modeled by the invoice reader but have no
    // corresponding slot in the reporting group. Check them independently
    // before projecting amounts and delivery information.
    private static IReadOnlyList<Issue> ReportingProjectionIssues(InvoiceDocument invoice)
    {
        var issues = new List<Issue>();
        var truncated = false;
        void Add(string message, string rule)
        {
            if (issues.Count < 999) issues.Add(new Issue("france-invoice-reporting-1.5", "information", message, rule));
            else truncated = true;
        }
        if (invoice.Delivery is { } delivery)
        {
            if (!string.IsNullOrWhiteSpace(delivery.Name)) Add("The reporting header delivery cannot retain the delivery party name.", "BR-FR-MAP-13");
            if (!string.IsNullOrWhiteSpace(delivery.LocationId) || !string.IsNullOrWhiteSpace(delivery.LocationScheme))
                Add("The reporting header delivery cannot retain its location identifier.", "BR-FR-MAP-13");
        }
        if (invoice.ReferencedInvoiceDate is not null && string.IsNullOrWhiteSpace(invoice.ReferencedInvoiceId))
            Add("A dated header reference requires an invoice identifier in the reporting target.", "BR-FR-MAP-13");
        foreach (var reference in invoice.AdditionalInvoiceReferences)
            if (reference.IssueDate is not null && string.IsNullOrWhiteSpace(reference.Id))
                Add("A dated header reference requires an invoice identifier in the reporting target.", "BR-FR-MAP-13");
        foreach (var adjustment in invoice.Adjustments)
            if (adjustment.BaseAmount is not null || adjustment.Percent is not null || adjustment.ReasonCode is not null || adjustment.Reason is not null)
                Add("The reporting document adjustment cannot retain its source base, rate or reason.", "BR-FR-MAP-13");
        // A reporting product carries its name but not the source product identifiers.
        foreach (var line in invoice.Lines)
            if (!string.IsNullOrWhiteSpace(line.SellerItemId) || !string.IsNullOrWhiteSpace(line.BuyerItemId) ||
                !string.IsNullOrWhiteSpace(line.StandardItemId) || !string.IsNullOrWhiteSpace(line.StandardItemScheme))
                Add("The reporting line cannot retain its source product identifiers or identifier scheme.", "BR-FR-MAP-13");
        foreach (var line in invoice.Lines)
        {
            // The reporting detail has no field for the buyer's accounting reference.
            if (!string.IsNullOrWhiteSpace(line.BuyerAccountingReference))
                Add("The reporting line cannot retain its buyer accounting reference.", "BR-FR-MAP-13");
            foreach (var adjustment in line.Adjustments ?? [])
                if (adjustment.BaseAmount is not null || adjustment.Percent is not null || adjustment.ReasonCode is not null || adjustment.Reason is not null ||
                    adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
                    Add("The reporting line adjustment cannot retain its source base, rate, reason or tax details.", "BR-FR-MAP-13");
        }
        if (truncated) issues.Add(new Issue("france-invoice-reporting-1.5", "information", "Further reporting projection diagnostics were omitted."));
        return issues.AsReadOnly();
    }

    // The neutral reader does not retain CII breakdown amount currencies. The
    // report can represent amounts explicitly denominated in invoice currency.
    private static void PrepareCiiVatBreakdownCurrenciesForReader(XElement root)
    {
        if (root.Name != Cii + "CrossIndustryInvoice") return;
        var settlements = root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
        if (settlements.Length != 1) throw new InvalidDataException("The CII invoice settlement is ambiguous.");
        var currencies = settlements[0].Elements(Ram + "InvoiceCurrencyCode").Take(2).ToArray();
        if (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value))
            throw new InvalidDataException("The CII invoice currency is ambiguous.");
        foreach (var tax in settlements[0].Elements(Ram + "ApplicableTradeTax"))
        {
            // The invoice reader selects one value for each tax scalar. Preserve
            // ambiguity as incomplete instead of dropping later source values.
            var scalarNames = new[] { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent", Ram + "ExemptionReasonCode", Ram + "ExemptionReason" };
            if (scalarNames.Any(name => tax.Elements(name).Skip(1).Any()))
                throw new InvalidDataException("A CII VAT breakdown repeats a classification field and cannot be projected losslessly.");
            // Reporting retains scalar values, not classification attributes or
            // nested content; do not silently discard those source details.
            if (tax.Elements().Where(field => scalarNames.Contains(field.Name)).Any(field =>
                field.HasElements || field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)))
                throw new InvalidDataException("A CII VAT breakdown classification contains metadata that cannot be projected losslessly.");
            var types = tax.Elements(Ram + "TypeCode").Take(2).ToArray();
            if (types.Length != 1 || types[0].HasElements || types[0].Value != "VAT") continue;
            // A reporting breakdown has one taxable amount and one tax amount;
            // duplicate source scalars cannot be represented without selecting one.
            if (tax.Elements(Ram + "BasisAmount").Skip(1).Any() || tax.Elements(Ram + "CalculatedAmount").Skip(1).Any())
                throw new InvalidDataException("A CII VAT breakdown repeats an amount that cannot be projected losslessly.");
            foreach (var amount in tax.Elements().Where(field => field.Name == Ram + "BasisAmount" || field.Name == Ram + "CalculatedAmount"))
            {
                // Other metadata is not representable even when the optional
                // currency attribute is absent and no reader adaptation is needed.
                if (amount.HasElements || amount.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "currencyID"))
                    throw new InvalidDataException("A CII VAT breakdown amount contains metadata that cannot be projected losslessly.");
                var currency = amount.Attribute("currencyID");
                if (currency is null) continue;
                if (string.IsNullOrWhiteSpace(currency.Value) || !string.Equals(currency.Value, currencies[0].Value, StringComparison.Ordinal))
                    throw new InvalidDataException("A CII VAT breakdown amount currency does not match the invoice currency.");
                currency.Remove();
            }
        }
    }

    private static void CheckUblVatBreakdownCategories(XElement root)
    {
        if (root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return;
        var currencies = root.Elements(Cbc + "DocumentCurrencyCode").Take(2).ToArray();
        foreach (var subtotal in root.Elements(Cac + "TaxTotal").Elements(Cac + "TaxSubtotal"))
        {
            // The invoice reader selects one scalar, so duplicates cannot
            // be represented by the single corresponding reporting field.
            if (subtotal.Elements(Cbc + "TaxableAmount").Skip(1).Any() || subtotal.Elements(Cbc + "TaxAmount").Skip(1).Any())
                throw new InvalidDataException("A UBL VAT breakdown repeats an amount that cannot be projected losslessly.");
            // The reporting subtotal has only taxable amount, tax amount and
            // tax category; other source content must not disappear silently.
            if (subtotal.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                subtotal.Elements().Any(field => field.Name != Cbc + "TaxableAmount" && field.Name != Cbc + "TaxAmount" && field.Name != Cac + "TaxCategory") ||
                subtotal.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw new InvalidDataException("A UBL VAT breakdown contains fields that cannot be projected losslessly.");
            foreach (var amount in subtotal.Elements().Where(field => field.Name == Cbc + "TaxableAmount" || field.Name == Cbc + "TaxAmount"))
            {
                // The neutral reader retains only the decimal, so a specified
                // currency must agree with the reporting invoice currency.
                if (amount.HasElements || amount.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && attribute.Name != "currencyID"))
                    throw new InvalidDataException("A UBL VAT breakdown amount contains metadata that cannot be projected losslessly.");
                if (amount.Attribute("currencyID") is { } currency &&
                    (currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currency.Value) || currency.Value != currencies[0].Value))
                    throw new InvalidDataException("A UBL VAT breakdown amount currency does not match the invoice currency.");
            }
            // The invoice reader selects one category. Do not silently drop
            // additional classifications when projecting to a reporting subtotal.
            if (subtotal.Elements(Cac + "TaxCategory").Skip(1).Any())
                throw new InvalidDataException("A UBL VAT breakdown repeats its category and cannot be projected losslessly.");
            foreach (var category in subtotal.Elements(Cac + "TaxCategory"))
            {
                // The reader also selects one value within the category.
                var scalarNames = new[] { Cbc + "ID", Cbc + "Percent", Cbc + "TaxExemptionReasonCode", Cbc + "TaxExemptionReason", Cac + "TaxScheme" };
                // The reporting category cannot carry other category or scheme
                // children, container attributes, or non-whitespace mixed text.
                if (category.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                    category.Elements().Any(field => !scalarNames.Contains(field.Name)) ||
                    category.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ||
                    category.Elements(Cac + "TaxScheme").Any(scheme =>
                        scheme.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                        scheme.Elements().Any(field => field.Name != Cbc + "ID") ||
                        scheme.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))))
                    throw new InvalidDataException("A UBL VAT category or tax scheme contains fields that cannot be projected losslessly.");
                if (scalarNames.Any(name => category.Elements(name).Skip(1).Any()))
                    throw new InvalidDataException("A UBL VAT category repeats a field and cannot be projected losslessly.");
                if (category.Elements(Cac + "TaxScheme").Any(scheme => scheme.Elements(Cbc + "ID").Skip(1).Any()))
                    throw new InvalidDataException("A UBL VAT tax scheme repeats its identifier and cannot be projected losslessly.");
                // The neutral reader retains only scalar text for these fields.
                var scalarFields = category.Elements().Where(field => scalarNames.Contains(field.Name) && field.Name != Cac + "TaxScheme")
                    .Concat(category.Elements(Cac + "TaxScheme").Elements(Cbc + "ID"));
                if (scalarFields.Any(field => field.HasElements || field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)))
                    throw new InvalidDataException("A UBL VAT classification contains metadata that cannot be projected losslessly.");
            }

        }
    }

    private static void PreparePriceAdjustmentsForReader(XElement root)
    {
        var cii = root.Name == Cii + "CrossIndustryInvoice";
        var lines = cii
            ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem")
            : root.Elements().Where(e => e.Name == Cac + "InvoiceLine" || e.Name == Cac + "CreditNoteLine");
        foreach (var line in lines)
        {
            var priceValues = cii
                ? line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements()
                    .Where(price => price.Name == Ram + "GrossPriceProductTradePrice" || price.Name == Ram + "NetPriceProductTradePrice")
                    .Elements().Where(field => field.Name == Ram + "ChargeAmount" || field.Name == Ram + "BasisQuantity")
                : line.Elements(Cac + "Price").Elements().Where(field => field.Name == Cbc + "PriceAmount" || field.Name == Cbc + "BaseQuantity");
            foreach (var field in priceValues) FrenchReportingExactDecimal.Parse(field.Value);
            if (cii)
            {
                // Flow 10.1 has one net/gross price pair and no typed-price
                // slot. Do not select one group and silently discard the rest.
                var priceGroups = line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements()
                    .Where(price => price.Name == Ram + "GrossPriceProductTradePrice" || price.Name == Ram + "NetPriceProductTradePrice");
                if (priceGroups.Any(price => price.Elements(Ram + "TypeCode").Any()))
                    throw new InvalidDataException("Typed CII line prices have no lossless representation in flow 10.1.");
                // The neutral reader does not retain CII price currencies. A price
                // in the invoice currency remains representable in the report.
                var priceAmounts = line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements()
                    .Where(price => price.Name == Ram + "GrossPriceProductTradePrice" || price.Name == Ram + "NetPriceProductTradePrice")
                    .Elements(Ram + "ChargeAmount");
                foreach (var amount in priceAmounts)
                {
                    var currency = amount.Attribute("currencyID");
                    if (currency is null) continue;
                    var invoiceCurrencies = root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement")
                        .Elements(Ram + "InvoiceCurrencyCode").Take(2).ToArray();
                    if (invoiceCurrencies.Length != 1 || invoiceCurrencies[0].HasElements || string.IsNullOrWhiteSpace(currency.Value) ||
                        !string.Equals(invoiceCurrencies[0].Value, currency.Value, StringComparison.Ordinal))
                        throw new InvalidDataException("A CII unit-price currency does not match the invoice currency.");
                    currency.Remove();
                }
            }
            var (charges, allowances) = PriceAdjustments(line, cii, root);
            var adjustments = (cii
                ? line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements(Ram + "GrossPriceProductTradePrice").Elements(Ram + "AppliedTradeAllowanceCharge")
                : line.Elements(Cac + "Price").Elements(Cac + "AllowanceCharge")).ToArray();
            if (adjustments.Length > 1)
            {
                if (adjustments.Any(adjustment => adjustment.Parent != adjustments[0].Parent))
                    throw new InvalidDataException("Price adjustments from different price groups cannot be combined.");
                var combined = new XElement(adjustments[0]);
                var indicator = cii ? combined.Element(Ram + "ChargeIndicator")!.Element(Udt + "Indicator")! : combined.Element(Cbc + "ChargeIndicator")!;
                indicator.Value = "false";
                var amount = cii ? combined.Element(Ram + "ActualAmount")! : combined.Element(Cbc + "Amount")!;
                amount.Value = FrenchReporting15Mapping.MapItemPriceAdjustment(allowances, charges).ToString(CultureInfo.InvariantCulture);
                if (!cii)
                {
                    combined.Elements(Cbc + "BaseAmount").Remove();
                    var firstBase = adjustments.SelectMany(adjustment => adjustment.Elements(Cbc + "BaseAmount")).FirstOrDefault();
                    if (firstBase is not null) amount.AddAfterSelf(new XElement(firstBase));
                }
                adjustments[0].ReplaceWith(combined);
                foreach (var adjustment in adjustments.Skip(1)) adjustment.Remove();
                adjustments = [combined];
            }
            foreach (var adjustment in adjustments)
            {
                var flag = cii ? adjustment.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator") : adjustment.Element(Cbc + "ChargeIndicator");
                if (flag?.Value.Trim() is "true" or "1") flag.Value = "false";
                // The reader does not model CII amount currencies. The raw
                // value was checked against the reporting invoice currency.
                if (cii) adjustment.Element(Ram + "ActualAmount")?.Attribute("currencyID")?.Remove();
            }
        }
    }

    private static (IReadOnlyList<decimal> Charges, IReadOnlyList<decimal> Allowances) PriceAdjustments(XElement line, bool cii, XElement root)
    {
        var charges = new List<decimal>(); var allowances = new List<decimal>();
        var adjustments = cii
            ? line.Elements(Ram + "SpecifiedLineTradeAgreement").Elements(Ram + "GrossPriceProductTradePrice").Elements(Ram + "AppliedTradeAllowanceCharge").Take(10001).ToArray()
            : line.Elements(Cac + "Price").Elements(Cac + "AllowanceCharge").Take(10001).ToArray();
        if (adjustments.Length > 10000)
            throw new InvalidDataException("Too many price adjustments.");
        decimal? grossBasis = null;
        foreach (var adjustment in adjustments)
        {
            var flagName = cii ? Ram + "ChargeIndicator" : Cbc + "ChargeIndicator";
            var amountName = cii ? Ram + "ActualAmount" : Cbc + "Amount";
            var flags = adjustment.Elements(flagName).Take(2).ToArray();
            var amounts = adjustment.Elements(amountName).Take(2).ToArray();
            var indicators = cii && flags.Length == 1 ? flags[0].Elements(Udt + "Indicator").Take(2).ToArray() : flags;
            var allowed = cii ? new[] { flagName, amountName } : new[] { flagName, amountName, Cbc + "BaseAmount" };
            if (adjustment.Attributes().Any(a => !a.IsNamespaceDeclaration) || adjustment.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) ||
                adjustment.Elements().Any(e => !allowed.Contains(e.Name)) || flags.Length != 1 || indicators.Length != 1 ||
                flags[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                (cii && (flags[0].Elements().Count() != 1 || flags[0].Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))) ||
                indicators[0].HasElements || indicators[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                amounts.Length != 1 || amounts[0].HasElements || amounts[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "currencyID") ||
                !decimal.TryParse(amounts[0].Value.Trim(' ', '\t', '\r', '\n'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
                throw new InvalidDataException("A price adjustment is missing or invalid.");
            var value = FrenchReportingExactDecimal.Parse(amounts[0].Value.Trim(' ', '\t', '\r', '\n'));
            var indicator = indicators[0].Value.Trim();
            if (indicator is not ("true" or "false" or "1" or "0")) throw new InvalidDataException("A price adjustment indicator is invalid.");
            var currency = (string?)amounts[0].Attribute("currencyID");
            var documentCurrencies = (cii
                ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "InvoiceCurrencyCode")
                : root.Elements(Cbc + "DocumentCurrencyCode")).Take(2).ToArray();
            if (currency is not null && (string.IsNullOrWhiteSpace(currency) || documentCurrencies.Length != 1 || documentCurrencies[0].HasElements || documentCurrencies[0].Value.Trim() != currency))
                throw new InvalidDataException("A price adjustment currency does not match the invoice currency.");
            if (!cii)
            {
                var bases = adjustment.Elements(Cbc + "BaseAmount").Take(2).ToArray();
                if (bases.Length > 1) throw new InvalidDataException("A UBL gross price basis is ambiguous.");
                if (bases.Length == 1)
                {
                    var basis = bases[0];
                    if (basis.HasElements || basis.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "currencyID") ||
                        !decimal.TryParse(basis.Value.Trim(' ', '\t', '\r', '\n'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var basisValue) ||
                        (string?)basis.Attribute("currencyID") is not string basisCurrency || documentCurrencies.Length != 1 ||
                        documentCurrencies[0].HasElements || basisCurrency != documentCurrencies[0].Value.Trim() ||
                        (grossBasis is not null && grossBasis != basisValue))
                        throw new InvalidDataException("A UBL gross price basis is ambiguous or has another currency.");
                    grossBasis = FrenchReportingExactDecimal.Parse(basis.Value.Trim(' ', '\t', '\r', '\n'));
                }
            }
            (indicator is "true" or "1" ? charges : allowances).Add(value);
        }
        return (charges.AsReadOnly(), allowances.AsReadOnly());
    }

    private static FrenchOrdinaryInvoiceReporting15Result Incomplete(string message) =>
        new(false, null, [new Issue("france-invoice-reporting-1.5", "information", message)]);
}
