// Builds a same-syntax source-bound flow 1 candidate from selected AFNOR mappings.
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>A selected-field flow 1 candidate; it does not establish full mapping coverage.</summary>
public sealed record FrenchInvoice15Flow1Candidate(byte[] Xml, string SourceSha256)
{
    public bool FullCoverageEstablished => false;
    public bool SelectedSchemaChecked { get; init; }
    public string? SchemaDescriptorSha256 { get; init; }
}

/// <summary>Authenticated facts needed to establish whether MAP-03 requires VAT on debits.</summary>
public sealed record FrenchInvoice15Flow1VatContext(string InputSha256, bool? IsServiceSupply, bool? SellerOptedVatOnDebits);

/// <summary>Composes selected source-derived transformations for an ordinary flow 1 invoice.</summary>
public static class FrenchInvoice15Flow1Builder
{
    private static readonly XNamespace Cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    /// <remarks>The caller authenticates the source, VATEX descriptions and selected schema. Grouped extraction and other flow 1 mappings are not established.</remarks>
    public static FrenchInvoice15Flow1Candidate Create(byte[] source, IReadOnlyDictionary<string, string>? verifiedDescriptions = null,
        XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
        => CreateWithVatContext(source, null, verifiedDescriptions, inputLimits, schema);

    /// <summary>Creates a selected candidate with source-bound VAT-on-debits facts.</summary>
    public static FrenchInvoice15Flow1Candidate CreateWithVatContext(byte[] source, FrenchInvoice15Flow1VatContext? vatContext,
        IReadOnlyDictionary<string, string>? verifiedDescriptions = null, XmlInputLimits? inputLimits = null, FrenchExchangeSchemaValidator? schema = null)
        => CreateCore(source, vatContext, verifiedDescriptions, inputLimits, schema, null);

    internal static FrenchInvoice15Flow1Candidate CreateGrouped(byte[] source, FrenchInvoice15Flow1VatContext? vatContext,
        IReadOnlyDictionary<string, string>? verifiedDescriptions, XmlInputLimits inputLimits, FrenchExchangeSchemaValidator? schema, string invoiceId) =>
        CreateCore(source, vatContext, verifiedDescriptions, inputLimits, schema, invoiceId);

    private static FrenchInvoice15Flow1Candidate CreateCore(byte[] source, FrenchInvoice15Flow1VatContext? vatContext,
        IReadOnlyDictionary<string, string>? verifiedDescriptions, XmlInputLimits? inputLimits, FrenchExchangeSchemaValidator? schema, string? groupInvoiceId)
    {
        ArgumentNullException.ThrowIfNull(source);
        var limits = inputLimits ?? new XmlInputLimits();
        using var scope = FrenchBoundedXml.UseLimits(limits);
        if (source.Length > limits.MaxBytes) throw new InvalidDataException("Invoice exceeds its input limit.");
        var snapshot = (byte[])source.Clone();
        if (vatContext is not null && (!string.Equals(vatContext.InputSha256, Convert.ToHexString(SHA256.HashData(snapshot)), StringComparison.OrdinalIgnoreCase) ||
            (vatContext.IsServiceSupply != false && vatContext.SellerOptedVatOnDebits != false &&
             (vatContext.IsServiceSupply is null || vatContext.SellerOptedVatOnDebits is null))))
            throw new InvalidDataException("VAT context is incomplete or not bound to the captured invoice.");
        var original = FrenchBoundedXml.Load(snapshot);
        if (original.DescendantsAndSelf(Ds + "Signature").Any() || original.Descendants(Cac + "Signature").Any())
            throw new InvalidDataException("A signed invoice cannot be changed into a flow 1 candidate.");
        var cii = original.Name == Cii + "CrossIndustryInvoice";
        if (!cii && original.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            original.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            throw new InvalidDataException("Unsupported invoice syntax.");
        var process = cii
            ? original.Elements(Cii + "ExchangedDocumentContext").Elements(Ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(Ram + "ID").Take(2).ToArray()
            : original.Elements(Cbc + "ProfileID").Take(2).ToArray();
        if (process.Length > 1 || process.Any(x => x.HasElements) || process.Any(x => x.Value is "S8" or "B8" or "M8" or "S9" or "B9" or "M9"))
            throw new InvalidDataException("Grouped or ambiguous invoice processes need separate flow allocation.");
        var transactions = cii ? original.Elements(Cii + "SupplyChainTradeTransaction").Take(2).ToArray() : [];
        if (cii && transactions.Length != 1) throw new InvalidDataException("The source transaction is ambiguous.");
        FrenchCorrection15Supplement.ValidateGroupInputs(original, transactions.SingleOrDefault(), cii);
        var sourceLines = French15ExtendedReader.Read(snapshot).Lines;
        if (sourceLines.Any(line => line.LineSubtype is not (null or "DETAIL" or "INFORMATION")))
            throw new InvalidDataException("Grouped or unrecognized source lines need separate flow allocation.");
        var rebate = FrenchInvoiceContext15.ReadDocumentType(snapshot) == "262" ? FrenchGlobalRebate15Mapping.ReadForFlow(snapshot) : null;
        var root = FrenchInvoice15AddressMapping.Map(snapshot);
        var lines = cii
            ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem").ToArray()
            : root.Elements(root.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine").ToArray();
        if (lines.Length != sourceLines.Count) throw new InvalidDataException("Source invoice lines are ambiguous.");
        for (var index = 0; index < lines.Length; index++)
            if (sourceLines[index].LineSubtype == "INFORMATION") lines[index].Remove();
        ValidateLineReferenceCardinality(root, cii);
        var addressBytes = FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
        root = groupInvoiceId is null ? FrenchInvoice15VatExemptionMapping.MapFlow1(addressBytes, verifiedDescriptions) :
            FrenchInvoice15VatExemptionMapping.MapGroupedFlow1(addressBytes, verifiedDescriptions, groupInvoiceId);
        if (cii)
        {
            foreach (var note in root.Elements(Cii + "ExchangedDocument").Elements(Ram + "IncludedNote"))
            {
                var subject = note.Elements(Ram + "SubjectCode").Take(2).ToArray();
                var content = note.Elements(Ram + "Content").Take(2).ToArray();
                if (subject.Length > 1 || content.Length > 1 || subject.Any(x => x.HasElements) || content.Any(x => x.HasElements)) throw new InvalidDataException("An invoice note is ambiguous.");
                if (content.Length == 1)
                {
                    if (subject.SingleOrDefault()?.Value == "TXD" && content[0].Value == "MEMBRE_ASSUJETTI_UNIQUE") content[0].Value = "Membre d'un assujetti unique";
                    content[0].Value = FrenchReporting15Mapping.TruncateReportingText(content[0].Value);
                }
            }
            foreach (var code in root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "ApplicableTradeTax").Elements(Ram + "DueDateTypeCode"))
            {
                if (code.HasElements) throw new InvalidDataException("An invoice VAT due-date code is ambiguous.");
                if (code.Value == "29") code.Value = "5";
            }
        }
        else
        {
            // UBL embeds the note subject in its five-character prefix.
            foreach (var note in root.Elements(Cbc + "Note"))
            {
                if (note.HasElements) throw new InvalidDataException("An invoice note is ambiguous.");
                var text = note.Value;
                var prefix = text.Length >= 5 && text[0] == '#' && text[4] == '#' ? text[..5] : "";
                var content = text[prefix.Length..];
                if (prefix == "#TXD#" && content == "MEMBRE_ASSUJETTI_UNIQUE") content = "Membre d'un assujetti unique";
                note.Value = prefix + FrenchReporting15Mapping.TruncateReportingText(content);
            }
            foreach (var code in root.Elements(Cac + "InvoicePeriod").Elements(Cbc + "DescriptionCode"))
            {
                if (code.HasElements) throw new InvalidDataException("An invoice VAT due-date code is ambiguous.");
                if (code.Value == "35") code.Value = "3";
            }
        }
        if (rebate is not null) MapGlobalRebate(root, cii, rebate);
        if (cii) { MapCiiGrossPriceFallback(root); MapCiiPriceAdjustments(root); }
        else { MapUblPriceAdjustments(root); MapUblGrossPriceFallback(root); }
        if (vatContext?.IsServiceSupply == true && vatContext.SellerOptedVatOnDebits == true) MapVatOnDebits(root, cii);
        MapOutOfScopeVatRates(root, cii);
        MapDeliveryTextLimits(root, cii);
        var output = FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
        if (schema is not null)
        {
            var validation = schema.CheckInvoice(output, limits);
            if (!validation.Complete || !validation.SchemaConformant) throw new InvalidDataException("The selected flow 1 schema rejected the candidate.");
        }
        return new(output, Convert.ToHexString(SHA256.HashData(snapshot)).ToLowerInvariant())
            { SelectedSchemaChecked = schema is not null, SchemaDescriptorSha256 = schema?.DescriptorSha256 };
    }
    // Annex A flow 1 EXT-FR-FE-BG-06 permits at most one prior invoice reference per line.
    private static void ValidateLineReferenceCardinality(XElement root, bool cii)
    {
        var lines = cii ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem") :
            root.Elements(root.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine");
        foreach (var line in lines)
        {
            var references = cii ? line.Elements(Ram + "SpecifiedLineTradeSettlement").Elements(Ram + "InvoiceReferencedDocument").Take(2).ToArray() :
                line.Elements(Cac + "BillingReference").Where(billing => !billing.Elements(Cac + "BillingReferenceLine").Any())
                    .SelectMany(billing => billing.Elements(Cac + "InvoiceDocumentReference"))
                    .Where(reference => !reference.Elements(Cbc + "DocumentStatusCode").Any()).Take(2).ToArray();
            if (references.Length > 1) throw new InvalidDataException("Flow 1 permits at most one prior invoice reference per line (EXT-FR-FE-BG-06).");
        }
    }

    // MAP-03 requires an independently established service supply and seller election.
    private static void MapVatOnDebits(XElement root, bool cii)
    {
        if (cii)
        {
            var taxes = root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement")
                .Elements(Ram + "ApplicableTradeTax").Where(t => t.Elements(Ram + "TypeCode").Count() == 1 && (string?)t.Element(Ram + "TypeCode") == "VAT").ToArray();
            if (taxes.Length == 0) throw new InvalidDataException("A VAT breakdown is required to map VAT on debits.");
            foreach (var tax in taxes)
            {
                var codes = tax.Elements(Ram + "DueDateTypeCode").Take(2).ToArray();
                if (codes.Length > 1 || codes.Any(x => x.HasElements) || (codes.Length == 1 && codes[0].Value != "5"))
                    throw new InvalidDataException("A VAT due-date code conflicts with the supplied VAT-on-debits context.");
                if (codes.Length == 0)
                {
                    var code = new XElement(Ram + "DueDateTypeCode", "5");
                    var next = tax.Element(Ram + "RateApplicablePercent");
                    if (next is null) tax.Add(code); else next.AddBeforeSelf(code);
                }
            }
        }
        else
        {
            var periods = root.Elements(Cac + "InvoicePeriod").Take(2).ToArray();
            if (periods.Length > 1) throw new InvalidDataException("The invoice period is ambiguous.");
            var period = periods.SingleOrDefault();
            if (period is null)
            {
                period = new XElement(Cac + "InvoicePeriod");
                var next = root.Elements().FirstOrDefault(e => e.Name.Namespace == Cac && e.Name != Cac + "Signature");
                if (next is null) root.Add(period); else next.AddBeforeSelf(period);
            }
            var codes = period.Elements(Cbc + "DescriptionCode").Take(2).ToArray();
            if (codes.Length > 1 || codes.Any(x => x.HasElements) || (codes.Length == 1 && codes[0].Value != "3"))
                throw new InvalidDataException("The VAT due-date code conflicts with the supplied VAT-on-debits context.");
            if (codes.Length == 0)
            {
                var code = new XElement(Cbc + "DescriptionCode", "3");
                var next = period.Elements().FirstOrDefault(e => e.Name == Cbc + "Description");
                if (next is null) period.Add(code); else next.AddBeforeSelf(code);
            }
        }
    }

    // Selected MAP-17/18/19/20 fields: delivery address, line delivery and line notes.
    private static void MapDeliveryTextLimits(XElement root, bool cii)
    {
        void Limit(XElement parent, XName name, int maximum)
        {
            var fields = parent.Elements(name).Take(2).ToArray();
            if (fields.Length > 1 || fields.Any(field => field.HasElements)) throw new InvalidDataException("A flow 1 text field is ambiguous.");
            if (fields.Length == 1) fields[0].Value = string.Concat(fields[0].Value.EnumerateRunes().Take(maximum).Select(rune => rune.ToString()));
        }
        void Address(XElement address, bool ciiAddress)
        {
            foreach (var name in ciiAddress ? new[] { Ram + "LineOne", Ram + "LineTwo", Ram + "LineThree", Ram + "CityName", Ram + "CountrySubDivisionName" } :
                new[] { Cbc + "StreetName", Cbc + "AdditionalStreetName", Cbc + "CityName", Cbc + "CountrySubentity" }) Limit(address, name, 255);
            Limit(address, ciiAddress ? Ram + "PostcodeCode" : Cbc + "PostalZone", 10);
            if (!ciiAddress)
                foreach (var line in address.Elements(Cac + "AddressLine")) Limit(line, Cbc + "Line", 255);
        }
        if (cii)
        {
            var transaction = root.Elements(Cii + "SupplyChainTradeTransaction").Single();
            foreach (var party in transaction.Elements(Ram + "ApplicableHeaderTradeDelivery").Elements(Ram + "ShipToTradeParty"))
                foreach (var address in party.Elements(Ram + "PostalTradeAddress")) Address(address, true);
            foreach (var line in transaction.Elements(Ram + "IncludedSupplyChainTradeLineItem"))
            {
                foreach (var country in line.Elements(Ram + "SpecifiedTradeProduct").Elements(Ram + "OriginTradeCountry")) Limit(country, Ram + "ID", 255);
                foreach (var note in line.Elements(Ram + "AssociatedDocumentLineDocument").Elements(Ram + "IncludedNote")) Limit(note, Ram + "Content", 1024);
                foreach (var party in line.Elements(Ram + "SpecifiedLineTradeDelivery").Elements(Ram + "ShipToTradeParty"))
                {
                    Limit(party, Ram + "Name", 100);
                    foreach (var address in party.Elements(Ram + "PostalTradeAddress")) Address(address, true);
                }
            }
        }
        else
        {
            foreach (var address in root.Elements(Cac + "Delivery").Elements(Cac + "DeliveryLocation").Elements(Cac + "Address")) Address(address, false);
            var lineName = root.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine";
            foreach (var line in root.Elements(lineName))
            {
                foreach (var country in line.Elements(Cac + "Item").Elements(Cac + "OriginCountry")) Limit(country, Cbc + "IdentificationCode", 255);
                foreach (var note in line.Elements(Cbc + "Note"))
                {
                    if (note.HasElements) throw new InvalidDataException("A flow 1 line note is ambiguous.");
                    var text = note.Value;
                    var prefix = text.Length >= 5 && text[0] == '#' && text[4] == '#' ? text[..5] : "";
                    var content = text[prefix.Length..];
                    note.Value = prefix + string.Concat(content.EnumerateRunes().Take(1024).Select(rune => rune.ToString()));
                }
                foreach (var delivery in line.Elements(Cac + "Delivery"))
                {
                    foreach (var party in delivery.Elements(Cac + "DeliveryParty").Elements(Cac + "PartyName")) Limit(party, Cbc + "Name", 100);
                    foreach (var address in delivery.Elements(Cac + "DeliveryLocation").Elements(Cac + "Address")) Address(address, false);
                }
            }
        }
    }

    // MAP-02: the source contract and period start become a dated prior reference.
    private static void MapGlobalRebate(XElement root, bool cii, FrenchGlobalRebate15Fields rebate)
    {
        XNamespace qdt = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100";
        var types = cii ? root.Elements(Cii + "ExchangedDocument").Elements(Ram + "TypeCode").Take(2).ToArray() :
            root.Elements(root.Name.LocalName == "Invoice" ? Cbc + "InvoiceTypeCode" : Cbc + "CreditNoteTypeCode").Take(2).ToArray();
        if (types.Length != 1 || types[0].HasElements || types[0].Value != "262") throw new InvalidDataException("The global rebate type is ambiguous.");
        types[0].Value = rebate.InvoiceType;
        if (cii)
        {
            var settlements = root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
            if (settlements.Length != 1) throw new InvalidDataException("The global rebate settlement is ambiguous.");
            var settlement = settlements[0];
            var references = settlement.Elements(Ram + "InvoiceReferencedDocument").Take(10001).ToArray();
            if (references.Length > 10000) throw new InvalidDataException("Too many source invoice references.");
            var matching = references.Any(reference =>
                (string?)reference.Element(Ram + "IssuerAssignedID") == rebate.PreviousInvoiceId &&
                reference.Element(Ram + "FormattedIssueDateTime")?.Element(qdt + "DateTimeString") is XElement date &&
                (string?)date.Attribute("format") == "102" && date.Value == rebate.PreviousInvoiceDate.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
            if (!matching)
            {
                var reference = new XElement(Ram + "InvoiceReferencedDocument", new XElement(Ram + "IssuerAssignedID", rebate.PreviousInvoiceId),
                    new XElement(Ram + "FormattedIssueDateTime", new XElement(qdt + "DateTimeString", new XAttribute("format", "102"), rebate.PreviousInvoiceDate.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
                var following = new HashSet<string>(StringComparer.Ordinal) { "ProFormaInvoiceReferencedDocument", "LetterOfCreditReferencedDocument", "FactoringAgreementReferencedDocument", "FactoringListReferencedDocument", "PayableSpecifiedTradeAccountingAccount", "ReceivableSpecifiedTradeAccountingAccount", "PurchaseSpecifiedTradeAccountingAccount", "SalesSpecifiedTradeAccountingAccount", "SpecifiedTradeSettlementFinancialCard", "SpecifiedAdvancePayment", "UltimatePayeeTradeParty" };
                var next = settlement.Elements().FirstOrDefault(e => e.Name.Namespace == Ram && following.Contains(e.Name.LocalName));
                if (references.Length != 0) references[^1].AddAfterSelf(reference);
                else if (next is null) settlement.Add(reference); else next.AddBeforeSelf(reference);
            }
        }
        else
        {
            var references = root.Elements(Cac + "BillingReference").Take(10001).ToArray();
            if (references.Length > 10000) throw new InvalidDataException("Too many source invoice references.");
            var matching = references.SelectMany(reference => reference.Elements(Cac + "InvoiceDocumentReference")).Any(reference =>
                (string?)reference.Element(Cbc + "ID") == rebate.PreviousInvoiceId &&
                reference.Element(Cbc + "IssueDate") is XElement date &&
                FrenchInvoice15DateSupplement.TryReadUblDate(date, out var parsed) && parsed == rebate.PreviousInvoiceDate);
            if (!matching)
            {
                var reference = new XElement(Cac + "BillingReference", new XElement(Cac + "InvoiceDocumentReference",
                    new XElement(Cbc + "ID", rebate.PreviousInvoiceId), new XElement(Cbc + "IssueDate", rebate.PreviousInvoiceDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))));
                var following = new HashSet<string>(StringComparer.Ordinal) { "DespatchDocumentReference", "ReceiptDocumentReference", "OriginatorDocumentReference", "ContractDocumentReference", "AdditionalDocumentReference", "ProjectReference", "Signature", "AccountingSupplierParty", "AccountingCustomerParty", "PayeeParty", "TaxRepresentativeParty", "Delivery", "PaymentMeans", "TaxTotal", "LegalMonetaryTotal", "InvoiceLine", "CreditNoteLine" };
                var next = root.Elements().FirstOrDefault(e => e.Name.Namespace == Cac && following.Contains(e.Name.LocalName));
                if (references.Length != 0) references[^1].AddAfterSelf(reference);
                else if (next is null) throw new InvalidDataException("The source has no insertion point for a prior reference.");
                else next.AddBeforeSelf(reference);
            }
        }
    }

    // MAP-21: CII flow 1 uses the net unit price when gross unit price is absent.
    private static void MapCiiGrossPriceFallback(XElement root)
    {
        var lines = root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem");
        foreach (var line in lines)
        {
            var agreements = line.Elements(Ram + "SpecifiedLineTradeAgreement").Take(2).ToArray();
            if (agreements.Length > 1) throw new InvalidDataException("A line price agreement is ambiguous.");
            if (agreements.Length == 0) continue;
            var agreement = agreements[0];
            var allPrices = agreement.Elements().Where(e => e.Name == Ram + "NetPriceProductTradePrice" || e.Name == Ram + "GrossPriceProductTradePrice").ToArray();
            if (allPrices.Any(price => price.Elements(Ram + "TypeCode").Take(2).Count() > 1 ||
                price.Elements(Ram + "TypeCode").Any(type => type.HasElements || string.IsNullOrWhiteSpace(type.Value))))
                throw new InvalidDataException("A typed price classification is ambiguous.");
            var net = allPrices.Where(price => price.Name == Ram + "NetPriceProductTradePrice" && !price.Elements(Ram + "TypeCode").Any()).Take(2).ToArray();
            var gross = allPrices.Where(price => price.Name == Ram + "GrossPriceProductTradePrice" && !price.Elements(Ram + "TypeCode").Any()).Take(2).ToArray();
            if (net.Length > 1 || gross.Length > 1) throw new InvalidDataException("An applied line price is ambiguous.");
            if (net.Length == 0) continue;
            var grossCharges = gross.Length == 0 ? [] : gross[0].Elements(Ram + "ChargeAmount").Take(2).ToArray();
            if (grossCharges.Length > 1 || grossCharges.Any(x => x.HasElements)) throw new InvalidDataException("The gross price is ambiguous.");
            if (grossCharges.Length == 1) continue;
            if (gross.Length == 1)
            {
                var adjustments = gross[0].Elements(Ram + "AppliedTradeAllowanceCharge").Take(10001).ToArray();
                if (adjustments.Length > 10000 || adjustments.Any(a =>
                {
                    var amounts = a.Elements(Ram + "ActualAmount").Take(2).ToArray();
                    return amounts.Length != 1 || amounts[0].HasElements ||
                        !decimal.TryParse(amounts[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                            System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount != 0m;
                }))
                    throw new InvalidDataException("A missing CII gross price conflicts with an existing price adjustment.");
            }
            var charges = net[0].Elements(Ram + "ChargeAmount").Take(2).ToArray();
            var bases = net[0].Elements(Ram + "BasisQuantity").Take(2).ToArray();
            if (charges.Length != 1 || bases.Length > 1 || charges.Any(x => x.HasElements) || bases.Any(x => x.HasElements))
                throw new InvalidDataException("A net price cannot be copied unambiguously to gross price.");
            if (gross.Length == 0)
            {
                var mapped = new XElement(Ram + "GrossPriceProductTradePrice", new XElement(charges[0]));
                if (bases.Length == 1) mapped.Add(new XElement(bases[0]));
                net[0].AddBeforeSelf(mapped);
            }
            else
            {
                var grossBases = gross[0].Elements(Ram + "BasisQuantity").Take(2).ToArray();
                if (grossBases.Length > 1 || grossBases.Any(x => x.HasElements)) throw new InvalidDataException("The gross price base is ambiguous.");
                var amount = new XElement(charges[0]);
                if (grossBases.Length == 1)
                {
                    var quantities = line.Elements(Ram + "SpecifiedLineTradeDelivery").Elements(Ram + "BilledQuantity").Take(2).ToArray();
                    var billedUnit = quantities.Length == 1 && !quantities[0].HasElements ? (string?)quantities[0].Attribute("unitCode") : null;
                    amount.Value = FrenchPriceBase15.Rebase(charges[0], bases.SingleOrDefault(), grossBases[0], billedUnit);
                }
                gross[0].AddFirst(amount);
                if (grossBases.Length == 0 && bases.Length == 1) gross[0].Elements(Ram + "ChargeAmount").Single().AddAfterSelf(new XElement(bases[0]));
            }
        }
    }

    // MAP-30 combines plain unit-price allowances and charges into a single allowance.
    private static void MapCiiPriceAdjustments(XElement root)
    {
        XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
        foreach (var gross in root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "IncludedSupplyChainTradeLineItem")
            .Elements(Ram + "SpecifiedLineTradeAgreement").Elements(Ram + "GrossPriceProductTradePrice").Where(price => !price.Elements(Ram + "TypeCode").Any()))
        {
            var adjustments = gross.Elements(Ram + "AppliedTradeAllowanceCharge").Take(10001).ToArray();
            if (adjustments.Length == 0) continue;
            if (adjustments.Length == 1)
            {
                // A sole allowance already is the MAP-30 result. Keep its reason,
                // percentage and basis rather than discarding or rejecting them.
                var flags = adjustments[0].Elements(Ram + "ChargeIndicator").Take(2).ToArray();
                var indicators = flags.Length == 1 ? flags[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                var amounts = adjustments[0].Elements(Ram + "ActualAmount").Take(2).ToArray();
                if (indicators.Length == 1 && !indicators[0].HasElements && indicators[0].Value.Trim() is "false" or "0" &&
                    amounts.Length == 1 && !amounts[0].HasElements &&
                    decimal.TryParse(amounts[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out _)) continue;
                if (FrenchSinglePriceCharge15.TryMap(adjustments[0], Ram + "ChargeIndicator", udt + "Indicator", Ram + "ActualAmount",
                    Ram + "BasisAmount", Ram + "CalculationPercent", Ram + "ReasonCode", Ram + "Reason")) continue;
            }
            if (adjustments.Length > 10000) throw new InvalidDataException("Too many price adjustments.");
            var reasons = CommonAdjustmentReasons(adjustments, Ram + "ReasonCode", Ram + "Reason");
            var basis = CommonPriceBasis(adjustments, Ram + "BasisAmount");
            decimal total = 0;
            string? currency = null;
            var missingCurrency = false;
            foreach (var adjustment in adjustments)
            {
                if (adjustment.Attributes().Any(a => !a.IsNamespaceDeclaration) || adjustment.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) ||
                    adjustment.Elements().Any(e => e.Name != Ram + "ChargeIndicator" && e.Name != Ram + "ActualAmount" && e.Name != Ram + "BasisAmount" && e.Name != Ram + "ReasonCode" && e.Name != Ram + "Reason"))
                    throw new InvalidDataException("A price adjustment contains fields that cannot be combined without loss.");
                var flags = adjustment.Elements(Ram + "ChargeIndicator").Take(2).ToArray();
                var indicators = flags.Length == 1 ? flags[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                var amounts = adjustment.Elements(Ram + "ActualAmount").Take(2).ToArray();
                if (indicators.Length != 1 || flags[0].Attributes().Any(a => !a.IsNamespaceDeclaration) ||
                    flags[0].Elements().Count() != 1 || flags[0].Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) ||
                    indicators[0].HasElements || indicators[0].Attributes().Any(a => !a.IsNamespaceDeclaration) || indicators[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                    amounts.Length != 1 || amounts[0].HasElements || amounts[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "currencyID") ||
                    !decimal.TryParse(amounts[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out var amount))
                    throw new InvalidDataException("A unit-price adjustment is ambiguous.");
                var declared = (string?)amounts[0].Attribute("currencyID");
                if (currency is not null && declared is not null && currency != declared) throw new InvalidDataException("Price adjustment currencies differ.");
                if (declared is null) missingCurrency = true;
                currency ??= declared;
                total = indicators[0].Value.Trim() is "true" or "1" ? checked(total - amount) : checked(total + amount);
            }
            ValidateCombinedCurrency(root, true, currency, missingCurrency);
            var combinedAmount = new XElement(Ram + "ActualAmount", total.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (currency is not null) combinedAmount.SetAttributeValue("currencyID", currency);
            var combined = new XElement(Ram + "AppliedTradeAllowanceCharge", new XElement(Ram + "ChargeIndicator", new XElement(udt + "Indicator", "false")));
            if (basis is not null) combined.Add(basis);
            combined.Add(combinedAmount);
            foreach (var reason in reasons) combined.Add(new XElement(reason));
            adjustments[0].AddBeforeSelf(combined);
            foreach (var adjustment in adjustments) adjustment.Remove();
        }
    }

    // An identical reason on every source adjustment still describes their
    // combined result; different reasons cannot be represented faithfully.
    private static XElement[] CommonAdjustmentReasons(XElement[] adjustments, XName codeName, XName textName)
    {
        XElement[]? common = null;
        foreach (var adjustment in adjustments)
        {
            var code = adjustment.Elements(codeName).Take(2).ToArray();
            var text = adjustment.Elements(textName).Take(2).ToArray();
            if (code.Length > 1 || text.Length > 1 || code.Concat(text).Any(field => field.HasElements))
                throw new InvalidDataException("A price adjustment reason is ambiguous.");
            var current = code.Concat(text).ToArray();
            if (common is not null && (common.Length != current.Length || !common.Zip(current).All(pair => XNode.DeepEquals(pair.First, pair.Second))))
                throw new InvalidDataException("Different price adjustment reasons cannot be combined without loss.");
            common ??= current;
        }
        return common ?? [];
    }

    // A shared basis can be retained verbatim. Different component rates have
    // no separate slots after aggregation, so the caller rejects them.
    private static XElement? CommonPriceBasis(XElement[] adjustments, XName basisName)
    {
        XElement? basis = null;
        bool? hasBasis = null;
        foreach (var adjustment in adjustments)
        {
            var bases = adjustment.Elements(basisName).Take(2).ToArray();
            if (bases.Length > 1 || (hasBasis is not null && hasBasis != (bases.Length == 1)))
                throw new InvalidDataException("Price adjustment bases cannot be combined without loss.");
            hasBasis = bases.Length == 1;
            if (bases.Length == 1)
            {
                var current = bases[0];
                if (current.HasElements || current.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "currencyID") ||
                    (current.Attribute("currencyID") is { } currency && string.IsNullOrWhiteSpace(currency.Value)) ||
                    !decimal.TryParse(current.Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out _) ||
                    (basis is not null && !XNode.DeepEquals(basis, current)))
                    throw new InvalidDataException("Price adjustment bases cannot be combined without loss.");
                basis ??= current;
            }
        }
        return basis is null ? null : new XElement(basis);
    }

    private static void ValidateCombinedCurrency(XElement root, bool cii, string? currency, bool missingCurrency)
    {
        if (currency is not null && string.IsNullOrWhiteSpace(currency))
            throw new InvalidDataException("A price adjustment currency is empty.");
        if (currency is null || !missingCurrency) return;
        var invoiceCurrencies = (cii
            ? root.Elements(Cii + "SupplyChainTradeTransaction").Elements(Ram + "ApplicableHeaderTradeSettlement").Elements(Ram + "InvoiceCurrencyCode")
            : root.Elements(Cbc + "DocumentCurrencyCode")).Take(2).ToArray();
        if (invoiceCurrencies.Length != 1 || invoiceCurrencies[0].HasElements || invoiceCurrencies[0].Value.Trim() != currency)
            throw new InvalidDataException("Price adjustment currencies cannot be combined unambiguously.");
    }

    // UBL represents the gross price as the price allowance's BaseAmount.
    private static void MapUblGrossPriceFallback(XElement root)
    {
        var lineName = root.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine";
        foreach (var line in root.Elements(lineName))
        {
            var prices = line.Elements(Cac + "Price").Take(2).ToArray();
            if (prices.Length > 1) throw new InvalidDataException("A UBL line price is ambiguous.");
            if (prices.Length == 0) continue;
            var price = prices[0];
            var net = price.Elements(Cbc + "PriceAmount").Take(2).ToArray();
            var allowances = price.Elements(Cac + "AllowanceCharge").Take(2).ToArray();
            if (net.Length > 1 || allowances.Length > 1) throw new InvalidDataException("A UBL gross price is ambiguous.");
            if (net.Length == 0) continue;
            if (net[0].HasElements || string.IsNullOrWhiteSpace(net[0].Value)) throw new InvalidDataException("A UBL net price is invalid.");
            var allowance = allowances.SingleOrDefault();
            if (allowance is not null)
            {
                var bases = allowance.Elements(Cbc + "BaseAmount").Take(2).ToArray();
                if (bases.Length > 1 || bases.Any(x => x.HasElements)) throw new InvalidDataException("A UBL gross price is ambiguous.");
                if (bases.Length == 1) continue;
                var indicators = allowance.Elements(Cbc + "ChargeIndicator").Take(2).ToArray();
                var adjustments = allowance.Elements(Cbc + "Amount").Take(2).ToArray();
                if (indicators.Length != 1 || indicators[0].HasElements || indicators[0].Value.Trim() is not ("false" or "0") ||
                    adjustments.Length != 1 || adjustments[0].HasElements ||
                    !decimal.TryParse(adjustments[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out var adjustment) || adjustment != 0m)
                    throw new InvalidDataException("A missing UBL gross price conflicts with an existing price adjustment.");
            }
            else
            {
                allowance = new XElement(Cac + "AllowanceCharge", new XElement(Cbc + "ChargeIndicator", "false"));
                var amount = new XElement(Cbc + "Amount", "0");
                if (net[0].Attribute("currencyID") is { } currency) amount.SetAttributeValue("currencyID", currency.Value);
                allowance.Add(amount);
                price.Add(allowance);
            }
            var gross = new XElement(Cbc + "BaseAmount", net[0].Value);
            if (net[0].Attribute("currencyID") is { } declaredCurrency) gross.SetAttributeValue("currencyID", declaredCurrency.Value);
            var next = allowance.Elements().FirstOrDefault(x => x.Name == Cbc + "AccountingCostCode" || x.Name == Cbc + "AccountingCost" || x.Name == Cac + "TaxCategory" || x.Name == Cac + "TaxTotal" || x.Name == Cac + "PaymentMeans");
            if (next is null) allowance.Add(gross); else next.AddBeforeSelf(gross);
        }
    }

    // MAP-30 combines UBL unit-price allowances and charges when no metadata is lost.
    private static void MapUblPriceAdjustments(XElement root)
    {
        var lineName = root.Name.LocalName == "Invoice" ? Cac + "InvoiceLine" : Cac + "CreditNoteLine";
        foreach (var price in root.Elements(lineName).Elements(Cac + "Price"))
        {
            var adjustments = price.Elements(Cac + "AllowanceCharge").Take(10001).ToArray();
            if (adjustments.Length == 0) continue;
            if (adjustments.Length == 1)
            {
                var flag = adjustments[0].Elements(Cbc + "ChargeIndicator").Take(2).ToArray();
                if (flag.Length == 1 && !flag[0].HasElements && flag[0].Value.Trim() is "false" or "0") continue;
                if (FrenchSinglePriceCharge15.TryMap(adjustments[0], Cbc + "ChargeIndicator", null, Cbc + "Amount",
                    Cbc + "BaseAmount", Cbc + "MultiplierFactorNumeric", Cbc + "AllowanceChargeReasonCode", Cbc + "AllowanceChargeReason")) continue;
            }
            if (adjustments.Length > 10000) throw new InvalidDataException("Too many unit-price adjustments.");
            var reasons = CommonAdjustmentReasons(adjustments, Cbc + "AllowanceChargeReasonCode", Cbc + "AllowanceChargeReason");
            var basis = CommonPriceBasis(adjustments, Cbc + "BaseAmount");
            decimal total = 0;
            string? currency = null;
            var missingCurrency = false;
            foreach (var adjustment in adjustments)
            {
                if (adjustment.Attributes().Any(a => !a.IsNamespaceDeclaration) || adjustment.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) ||
                    adjustment.Elements().Any(e => e.Name != Cbc + "ChargeIndicator" && e.Name != Cbc + "Amount" && e.Name != Cbc + "BaseAmount" && e.Name != Cbc + "AllowanceChargeReasonCode" && e.Name != Cbc + "AllowanceChargeReason"))
                    throw new InvalidDataException("A price adjustment contains fields that cannot be combined without loss.");
                var flags = adjustment.Elements(Cbc + "ChargeIndicator").Take(2).ToArray();
                var amounts = adjustment.Elements(Cbc + "Amount").Take(2).ToArray();
                var bases = adjustment.Elements(Cbc + "BaseAmount").Take(2).ToArray();
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Attributes().Any(a => !a.IsNamespaceDeclaration) || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                    amounts.Length != 1 || amounts[0].HasElements || amounts[0].Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "currencyID") ||
                    bases.Length > 1 || bases.Any(x => x.HasElements || x.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != "currencyID")) ||
                    !decimal.TryParse(amounts[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                        System.Globalization.CultureInfo.InvariantCulture, out var amount))
                    throw new InvalidDataException("A UBL unit-price adjustment is ambiguous.");
                var declared = (string?)amounts[0].Attribute("currencyID");
                if (currency is not null && declared is not null && currency != declared) throw new InvalidDataException("Price adjustment currencies differ.");
                if (declared is null) missingCurrency = true;
                currency ??= declared;
                total = flags[0].Value.Trim() is "true" or "1" ? checked(total - amount) : checked(total + amount);
            }
            ValidateCombinedCurrency(root, false, currency, missingCurrency);
            var combinedAmount = new XElement(Cbc + "Amount", total.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (currency is not null) combinedAmount.SetAttributeValue("currencyID", currency);
            var combined = new XElement(Cac + "AllowanceCharge", new XElement(Cbc + "ChargeIndicator", "false"));
            foreach (var reason in reasons) combined.Add(new XElement(reason));
            combined.Add(combinedAmount);
            if (basis is not null) combined.Add(basis);
            adjustments[0].AddBeforeSelf(combined);
            foreach (var adjustment in adjustments) adjustment.Remove();
        }
    }

    // MAP-12 and MAP-31: absent rates for VAT category O are zero in flow 1.
    private static void MapOutOfScopeVatRates(XElement root, bool cii)
    {
        var categories = cii
            ? root.Descendants().Where(x =>
                (x.Name == Ram + "ApplicableTradeTax" && (x.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement" || x.Parent?.Name == Ram + "SpecifiedLineTradeSettlement")) ||
                (x.Name == Ram + "CategoryTradeTax" && x.Parent?.Name == Ram + "SpecifiedTradeAllowanceCharge" && x.Parent.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement"))
            : root.Descendants().Where(x =>
                (x.Name == Cac + "TaxCategory" && x.Parent?.Name == Cac + "TaxSubtotal" && x.Parent.Parent?.Name == Cac + "TaxTotal" && x.Parent.Parent.Parent == root) ||
                (x.Name == Cac + "TaxCategory" && x.Parent?.Name == Cac + "AllowanceCharge" && x.Parent.Parent == root) ||
                (x.Name == Cac + "ClassifiedTaxCategory" && x.Parent?.Name == Cac + "Item"));
        foreach (var category in categories)
        {
            var code = category.Elements(cii ? Ram + "CategoryCode" : Cbc + "ID").Take(2).ToArray();
            var rates = category.Elements(cii ? Ram + "RateApplicablePercent" : Cbc + "Percent").Take(2).ToArray();
            var schemes = cii ? category.Elements(Ram + "TypeCode").Take(2).ToArray() :
                category.Elements(Cac + "TaxScheme").SelectMany(s => s.Elements(Cbc + "ID")).Take(2).ToArray();
            if (code.Length > 1 || rates.Length > 1 || schemes.Length > 1 ||
                code.Any(x => x.HasElements) || rates.Any(x => x.HasElements) || schemes.Any(x => x.HasElements))
                throw new InvalidDataException("A mapped VAT category, scheme or rate is ambiguous.");
            if (schemes.SingleOrDefault()?.Value != "VAT") continue;
            if (rates.Length == 1)
            {
                if (!decimal.TryParse(rates[0].Value, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var suppliedRate) || !FrenchReporting15Mapping.IsAllowedReportingVatRate(suppliedRate))
                    throw new InvalidDataException("A VAT rate cannot be mapped to an allowed flow 1 value (MAP-12).");
                rates[0].Value = suppliedRate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                continue;
            }
            if (code.SingleOrDefault()?.Value != "O") continue;
            var rate = new XElement(cii ? Ram + "RateApplicablePercent" : Cbc + "Percent", "0");
            if (cii) category.Add(rate);
            else
            {
                var next = category.Elements().FirstOrDefault(x => x.Name == Cbc + "BaseUnitMeasure" || x.Name == Cbc + "PerUnitAmount" ||
                    x.Name == Cbc + "TaxExemptionReasonCode" || x.Name == Cbc + "TaxExemptionReason" || x.Name == Cac + "TaxScheme");
                if (next is null) category.Add(rate); else next.AddBeforeSelf(rate);
            }
        }
    }

}
