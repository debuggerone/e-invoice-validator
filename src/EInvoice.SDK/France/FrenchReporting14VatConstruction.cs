// Adds version-specific VAT breakdowns to an explicitly supplied 1.4 report template.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Caller attestation binding the source invoice and report template snapshots.</summary>
public sealed record FrenchReporting14VatBinding(string InvoiceSha256, string TemplateSha256)
{
    /// <summary>Optional caller-attested zero-based source-to-template line positions, bound to both input hashes.</summary>
    public IReadOnlyDictionary<int, int>? LineBindings { get; init; }
}
/// <summary>A selected-field report and the original 1.4 package's assessment, if construction succeeded.</summary>
public sealed record FrenchReporting14VatConstructionResult(byte[]? Xml, FrenchReporting14PackageResult? Assessment, IReadOnlyList<Issue> Issues)
{
    /// <summary>These selected fields and package checks do not establish full reporting conformance.</summary>
    public bool FullCoverageEstablished => false;
    /// <summary>Source typed-price groups retained when they prevent 1.4 projection; positions refer to the bound invoice.</summary>
    public IReadOnlyList<FrenchReporting14TypedPriceSnapshot> TypedPrices { get; init; } = [];
    /// <summary>Whether the bounded CII typed-price inventory was completely captured.</summary>
    public bool TypedPriceInventoryComplete { get; init; }
    /// <summary>Tax-point values that cannot be represented per breakdown in the 1.4 report.</summary>
    public IReadOnlyList<FrenchReporting14UnmappedTaxPoint> UnmappedTaxPoints { get; init; } = [];
}

/// <summary>Constructs a 1.4 transaction report by adding mapped VAT to a caller-supplied template.</summary>
public static class FrenchReporting14VatConstruction
{
    public static FrenchReporting14VatConstructionResult Create(byte[] invoiceXml, byte[] templateXml,
        FrenchReporting14VatBinding binding, FrenchReporting14Package package)
    {
        ArgumentNullException.ThrowIfNull(invoiceXml);
        ArgumentNullException.ThrowIfNull(templateXml);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(package);
        var limits = new XmlInputLimits();
        if (invoiceXml.Length > limits.MaxBytes || templateXml.Length > limits.MaxBytes)
            return Incomplete("The invoice or report template exceeds the input limit.");
        var invoice = (byte[])invoiceXml.Clone();
        var template = (byte[])templateXml.Clone();
        static string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
        if (!string.Equals(binding.InvoiceSha256, Hash(invoice), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(binding.TemplateSha256, Hash(template), StringComparison.OrdinalIgnoreCase))
            return Incomplete("The supplied source binding does not identify both exact inputs.");
        var projection = FrenchReporting14VatProjection.Create(invoice);
        if (!projection.Complete)
        {
            // A typed price has no type-code slot in Flux 10.1. Preserve the
            // complete source groups for review while keeping the result incomplete.
            var inventory = FrenchReporting14TypedPriceInventory.Capture(invoice, limits);
            return new(null, null, projection.Issues) { TypedPrices = inventory.Prices, TypedPriceInventoryComplete = inventory.Complete,
                UnmappedTaxPoints = projection.UnmappedTaxPoints };
        }
        var parsed = InvoiceXml.Read(invoice);
        if (!parsed.Succeeded || parsed.Document is null) return Incomplete("The source invoice could not be read.");
        try
        {
            using var scope = FrenchBoundedXml.UseLimits(limits);
            var root = FrenchBoundedXml.Load(template);
            var reports = root.Elements("TransactionsReport").Take(2).ToArray();
            if (root.Name != XName.Get("Report") || reports.Length != 1 || root.Elements("PaymentsReport").Any())
                return Incomplete("The template must contain one transaction report and no payment report.");
            var groups = reports[0].Elements().Where(e => e.Name == XName.Get("Invoice") || e.Name == XName.Get("Transactions")).Take(2).ToArray();
            if (groups.Length != 1 || groups[0].Name != XName.Get("Invoice"))
                return Incomplete("The template must contain one invoice group.");
            var target = groups[0];
            var ids = target.Elements("Id").Take(2).ToArray();
            var dates = target.Elements("IssueDate").Take(2).ToArray();
            var currencies = target.Elements("CurrencyCode").Take(2).ToArray();
            var totals = target.Elements("MonetaryTotal").Take(2).ToArray();
            if (ids.Length > 1 || dates.Length > 1 || currencies.Length > 1 || totals.Length != 1 ||
                ids.Concat(dates).Concat(currencies).Any(e => e.HasElements || e.Attributes().Any(a => !a.IsNamespaceDeclaration)) ||
                string.IsNullOrWhiteSpace(parsed.Document.Id) || ids.Any(id => id.Value != parsed.Document.Id) ||
                parsed.Document.IssueDate is not DateOnly date || dates.Any(field => field.Value != date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)) ||
                string.IsNullOrWhiteSpace(parsed.Document.CurrencyCode) || currencies.Any(currency => currency.Value != parsed.Document.CurrencyCode) ||
                target.Elements("TaxSubTotal").Any())
                return Incomplete("The template invoice identity, currency or VAT insertion point is missing, conflicting or ambiguous.");
            // BT-1 and BT-2 map to TT-19 and TT-20. Preserve any supplied
            // matching values and insert missing values in the 1.4 XSD order.
            var invoiceId = ids.SingleOrDefault();
            if (invoiceId is null) { invoiceId = new XElement("Id", parsed.Document.Id); target.AddFirst(invoiceId); }
            var issueDate = dates.SingleOrDefault();
            if (issueDate is null) { issueDate = new XElement("IssueDate", date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)); invoiceId.AddAfterSelf(issueDate); }
            // TT-21 is mapped from BT-3. Type 262 requires the separate global
            // rebate transformation, which this selected-field path cannot perform.
            var types = target.Elements("TypeCode").Take(2).ToArray();
            var sourceType = parsed.Document.TypeCode;
            if (string.IsNullOrWhiteSpace(sourceType) || sourceType == "262" || types.Length > 1 ||
                types.Any(type => type.HasElements || type.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || type.Value != sourceType))
                return Incomplete("The invoice type is missing, conflicting or needs an unsupported transformation.");
            var mappedType = types.SingleOrDefault();
            if (mappedType is null) { mappedType = new XElement("TypeCode", sourceType); issueDate.AddAfterSelf(mappedType); }
            // BT-5 maps directly to TT-22; the original 1.4 package remains
            // responsible for validating the resulting currency and report.
            var mappedCurrency = currencies.SingleOrDefault();
            if (mappedCurrency is null) { mappedCurrency = new XElement("CurrencyCode", parsed.Document.CurrencyCode); mappedType.AddAfterSelf(mappedCurrency); }
            // BT-9 maps to TT-201 where supplied. A template date cannot be
            // accepted without a matching source date and scalar representation.
            var dueDates = target.Elements("DueDate").Take(2).ToArray();
            var sourceDueDate = parsed.Document.DueDate;
            if (dueDates.Length > 1 || dueDates.Any(field => field.HasElements ||
                field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || sourceDueDate is null ||
                field.Value != sourceDueDate.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture)))
                return Incomplete("The template due date is ambiguous, unsupported or differs from the source.");
            if (dueDates.Length == 0 && sourceDueDate is DateOnly mappedDueDate)
                mappedCurrency.AddAfterSelf(new XElement("DueDate", mappedDueDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)));
            // The 1.4 annex maps BT-8 code 3 (UBL) or 5 (CII) to TT-24.
            // CII code 5 is retained only after every breakdown agrees.
            var dueCodes = target.Elements("TaxDueDateTypeCode").Take(2).ToArray();
            var sourceDueCode = projection.TaxDueDateTypeCode ?? parsed.Document.TaxPointDateCode;
            if (dueCodes.Length > 1 || dueCodes.Any(field => field.HasElements ||
                field.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || field.Value != sourceDueCode) ||
                (sourceDueCode is not null && !((sourceDueCode == "3" &&
                    parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) ||
                    (sourceDueCode == "5" && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice))))
                return Incomplete("The VAT due-date code is missing, conflicting or unsupported by the 1.4 mapping.");
            if (dueCodes.Length == 0 && sourceDueCode is not null)
            {
                var duePositions = target.Elements("DueDate").Take(2).ToArray();
                var mappedCurrencies = target.Elements("CurrencyCode").Take(2).ToArray();
                if (duePositions.Length > 1 || mappedCurrencies.Length != 1)
                    return Incomplete("The VAT due-date code insertion point is ambiguous.");
                (duePositions.SingleOrDefault() ?? mappedCurrencies[0]).AddAfterSelf(new XElement("TaxDueDateTypeCode", sourceDueCode));
            }
            // BT-23/BT-24 map to the required 1.4 business-process group
            // TT-28/TT-29. Do not select or invent a source profile.
            var processId = parsed.Document.ProcessId;
            var profileId = parsed.Document.CustomizationId;
            if (string.IsNullOrWhiteSpace(processId) || string.IsNullOrWhiteSpace(profileId))
                return Incomplete("The source invoice business process or specification identifier is missing.");
            var sourceProcess = new XElement("BusinessProcess", new XElement("ID", processId), new XElement("TypeID", profileId));
            var templateProcesses = target.Elements("BusinessProcess").Take(2).ToArray();
            if (templateProcesses.Length > 1 || (templateProcesses.Length == 1 &&
                (templateProcesses[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                 templateProcesses[0].Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ||
                 (templateProcesses[0].HasElements && !XNode.DeepEquals(templateProcesses[0], sourceProcess)))))
                return Incomplete("The template business process conflicts with the source or contains unsupported data.");
            if (templateProcesses.Length == 1 && !templateProcesses[0].HasElements) templateProcesses[0].ReplaceWith(sourceProcess);
            else if (templateProcesses.Length == 0)
            {
                var following = target.Elements("ReferencedDocument").FirstOrDefault() ?? target.Elements("Seller").FirstOrDefault();
                if (following is null) return Incomplete("The business process insertion point is ambiguous.");
                following.AddBeforeSelf(sourceProcess);
            }
            // BT-21/BT-22 map to the repeated 1.4 invoice note fields TT-26/27.
            // Decode only the reader's explicit subject prefix; preserve occurrence
            // order and leave unknown metadata to the source reader/package checks.
            var invoiceNotes = new List<XElement>();
            void AddSourceNote(string? content, string? subject)
            {
                if (content is null) throw new InvalidDataException("A source note has no content.");
                if (subject is not null)
                {
                    var prefix = "#" + subject + "#";
                    if (string.IsNullOrWhiteSpace(subject) || !content.StartsWith(prefix, StringComparison.Ordinal))
                        throw new InvalidDataException("A source note subject is ambiguous.");
                    content = content[prefix.Length..];
                }
                if (string.IsNullOrWhiteSpace(content)) throw new InvalidDataException("A source note has no content.");
                invoiceNotes.Add(new XElement("IncludedNote", subject is null ? null : new XElement("Subject", subject), new XElement("Content", content)));
            }
            var noteDocument = parsed.Document;
            if (noteDocument.AdditionalNotes.Count > 10000 ||
                (noteDocument.AdditionalNoteSubjectCodes.Count != 0 && noteDocument.AdditionalNoteSubjectCodes.Count != noteDocument.AdditionalNotes.Count) ||
                (noteDocument.Note is null && noteDocument.NoteSubjectCode is not null))
                return Incomplete("The source invoice notes are ambiguous or exceed the limit.");
            if (noteDocument.Note is not null) AddSourceNote(noteDocument.Note, noteDocument.NoteSubjectCode);
            for (var index = 0; index < noteDocument.AdditionalNotes.Count; index++)
                AddSourceNote(noteDocument.AdditionalNotes[index], noteDocument.AdditionalNoteSubjectCodes.Count == 0 ? null : noteDocument.AdditionalNoteSubjectCodes[index]);
            var templateNotes = target.Elements("IncludedNote").Take(10001).ToArray();
            if (templateNotes.Length > 0 && (templateNotes.Length != invoiceNotes.Count ||
                !templateNotes.Zip(invoiceNotes).All(pair => XNode.DeepEquals(pair.First, pair.Second))))
                return Incomplete("The template invoice notes conflict with the source or contain unsupported data.");
            if (templateNotes.Length == 0 && invoiceNotes.Count != 0)
            {
                var processes = target.Elements("BusinessProcess").Take(2).ToArray();
                if (processes.Length != 1) return Incomplete("The invoice note insertion point is ambiguous.");
                processes[0].AddBeforeSelf(invoiceNotes);
            }
            // The 1.4 workbook maps seller country BT-40 to mandatory TT-35.
            // Its report address has no other fields; never overwrite any
            // pre-existing address content that cannot be represented here.
            var sellerNodes = target.Elements("Seller").Take(2).ToArray();
            var sellerCountry = parsed.Document.Seller?.CountryCode;
            if (sellerNodes.Length != 1 || string.IsNullOrWhiteSpace(sellerCountry))
                return Incomplete("The source seller country or template seller is missing or ambiguous.");
            // BT-30/BT-30-1 map to TT-33/TT-33-1. Only the direct legal-ID
            // schemes are projected; foreign derived identifiers need facts
            // and transformations that this selected-field path does not infer.
            var sellerCompany = parsed.Document.Seller?.CompanyId;
            var sellerScheme = parsed.Document.Seller?.CompanyScheme;
            if (string.IsNullOrWhiteSpace(sellerCompany) || sellerScheme is not ("0002" or "0223" or "0227" or "0228" or "0229"))
                return Incomplete("The source seller legal identifier or its supported scheme is missing or ambiguous.");
            // In 1.4, scheme 0223 identifies the intra-EU VAT number. Require
            // the explicitly sourced VAT ID to agree; EU membership remains an
            // external fact and is not inferred from a partial country list.
            if (sellerScheme == "0223" && (sellerCountry == "FR" || parsed.Document.Seller?.VatId != sellerCompany))
                return Incomplete("The seller's 0223 identifier is inconsistent with its source VAT identifier or country.");
            // G2.19 defines 0227 as country plus the first 16 name characters.
            // Country membership outside the EU remains an external fact.
            if (sellerScheme == "0227" && !MatchesOutsideEuIdentifier(sellerCompany, sellerCountry, parsed.Document.Seller?.Name))
                return Incomplete("The seller's 0227 identifier does not match its source country and legal name.");
            var sellerCompanyIds = sellerNodes[0].Elements("CompanyId").Take(2).ToArray();
            var mappedSellerCompany = new XElement("CompanyId", new XAttribute("schemeId", sellerScheme), sellerCompany);
            if (sellerCompanyIds.Length > 1 || (sellerCompanyIds.Length == 1 && !XNode.DeepEquals(sellerCompanyIds[0], mappedSellerCompany)))
                return Incomplete("The template seller company identifier conflicts with the source or contains unsupported data.");
            if (sellerCompanyIds.Length == 0) sellerNodes[0].AddFirst(mappedSellerCompany);
            // BT-31 maps to TT-34 with the 1.4 VAT qualifier. The source
            // value is not a substitute for the separately required CompanyId.
            var sellerVat = parsed.Document.Seller?.VatId;
            var registrations = sellerNodes[0].Elements("TaxRegistrationId").Take(2).ToArray();
            if (registrations.Length > 1 || (string.IsNullOrWhiteSpace(sellerVat) && registrations.Length != 0))
                return Incomplete("The seller VAT identifier is missing or ambiguous.");
            if (!string.IsNullOrWhiteSpace(sellerVat))
            {
                var mappedRegistration = new XElement("TaxRegistrationId", new XAttribute("qualifyingId", "VAT"), sellerVat);
                if (registrations.Length == 1 && !XNode.DeepEquals(registrations[0], mappedRegistration))
                    return Incomplete("The template seller VAT identifier conflicts with the source or contains unsupported data.");
                if (registrations.Length == 0)
                {
                    var sellerIds = sellerNodes[0].Elements("CompanyId").Take(2).ToArray();
                    if (sellerIds.Length != 1) return Incomplete("The seller VAT identifier insertion point is ambiguous.");
                    sellerIds[0].AddAfterSelf(mappedRegistration);
                }
            }
            var addresses = sellerNodes[0].Elements("PostalAddress").Take(2).ToArray();
            if (addresses.Length > 1 || addresses.Any(address => address.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                address.Elements().Any(field => field.Name != XName.Get("CountryId")) ||
                address.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))))
                return Incomplete("The template seller address contains ambiguous or unsupported data.");
            if (addresses.Length == 0)
                sellerNodes[0].Add(new XElement("PostalAddress", new XElement("CountryId", sellerCountry)));
            else
            {
                var countries = addresses[0].Elements("CountryId").Take(2).ToArray();
                if (countries.Length > 1 || countries.Any(country => country.HasElements ||
                    country.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || country.Value != sellerCountry))
                    return Incomplete("The template seller country conflicts with the source or is ambiguous.");
                if (countries.Length == 0) addresses[0].Add(new XElement("CountryId", sellerCountry));
            }
            // The 1.4 workbook maps BT-25/26 to repeated TT-30/31.
            // Preserve occurrence order and reject dated references without IDs.
            var references = new List<InvoiceReference>();
            if (parsed.Document.ReferencedInvoiceId is not null || parsed.Document.ReferencedInvoiceDate is not null)
                references.Add(new InvoiceReference(parsed.Document.ReferencedInvoiceId, parsed.Document.ReferencedInvoiceDate));
            references.AddRange(parsed.Document.AdditionalInvoiceReferences);
            if (references.Count > 10000 || references.Any(reference => reference is null || string.IsNullOrWhiteSpace(reference.Id)))
                return Incomplete("The source previous-invoice references are missing an identifier or exceed the limit.");
            var mappedReferences = references.Select(reference => new XElement("ReferencedDocument",
                new XElement("ID", reference.Id), reference.IssueDate is DateOnly referenceDate
                    ? new XElement("IssueDate", referenceDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)) : null)).ToArray();
            var suppliedReferences = target.Elements("ReferencedDocument").Take(10001).ToArray();
            if (suppliedReferences.Length > 0 && (suppliedReferences.Length != mappedReferences.Length ||
                !suppliedReferences.Zip(mappedReferences).All(pair => XNode.DeepEquals(pair.First, pair.Second))))
                return Incomplete("The template previous-invoice references conflict with the source or contain unsupported data.");
            if (suppliedReferences.Length == 0 && mappedReferences.Length != 0)
            {
                var sellers = target.Elements("Seller").Take(2).ToArray();
                if (sellers.Length != 1) return Incomplete("The previous-invoice reference insertion point is ambiguous.");
                sellers[0].AddBeforeSelf(mappedReferences);
            }
            // BT-55 maps to TT-39 when a buyer is present. The caller must
            // supply the buyer group so other identity fields are not invented.
            var buyers = target.Elements("Buyer").Take(2).ToArray();
            if (buyers.Length > 1 || (buyers.Length == 0 && parsed.Document.Buyer is not null))
                return Incomplete("The source buyer has no unambiguous template buyer group.");
            if (buyers.Length == 1)
            {
                var buyerCountry = parsed.Document.Buyer?.CountryCode;
                if (string.IsNullOrWhiteSpace(buyerCountry)) return Incomplete("The source buyer country is missing.");
                // BT-47 and its scheme map to TT-36/TT-37. Foreign derived
                // identifiers are deliberately not inferred from other fields.
                var buyerCompany = parsed.Document.Buyer?.CompanyId;
                var buyerScheme = parsed.Document.Buyer?.CompanyScheme;
                var buyerCompanyIds = buyers[0].Elements("CompanyId").Take(2).ToArray();
                if (buyerCompanyIds.Length > 1 || (string.IsNullOrWhiteSpace(buyerCompany) &&
                    (buyerCompanyIds.Length != 0 || !string.IsNullOrWhiteSpace(buyerScheme))))
                    return Incomplete("The buyer legal identifier is missing or ambiguous.");
                if (!string.IsNullOrWhiteSpace(buyerCompany))
                {
                    if (buyerScheme is not ("0002" or "0223" or "0227" or "0228" or "0229"))
                        return Incomplete("The buyer legal identifier scheme is unsupported or ambiguous.");
                    if (buyerScheme == "0223" && (buyerCountry == "FR" || parsed.Document.Buyer?.VatId != buyerCompany))
                        return Incomplete("The buyer's 0223 identifier is inconsistent with its source VAT identifier or country.");
                    if (buyerScheme == "0227" && !MatchesOutsideEuIdentifier(buyerCompany, buyerCountry, parsed.Document.Buyer?.Name))
                        return Incomplete("The buyer's 0227 identifier does not match its source country and legal name.");
                    var mappedBuyerCompany = new XElement("CompanyId", new XAttribute("schemeId", buyerScheme), buyerCompany);
                    if (buyerCompanyIds.Length == 1 && !XNode.DeepEquals(buyerCompanyIds[0], mappedBuyerCompany))
                        return Incomplete("The template buyer company identifier conflicts with the source or contains unsupported data.");
                    if (buyerCompanyIds.Length == 0) buyers[0].AddFirst(mappedBuyerCompany);
                }
                // BT-48 maps to TT-38, qualified as VAT in the 1.4 rules.
                // The optional buyer CompanyId is a separate source field.
                var buyerVat = parsed.Document.Buyer?.VatId;
                var buyerRegistrations = buyers[0].Elements("TaxRegistrationId").Take(2).ToArray();
                if (buyerRegistrations.Length > 1 || (string.IsNullOrWhiteSpace(buyerVat) && buyerRegistrations.Length != 0))
                    return Incomplete("The buyer VAT identifier is missing or ambiguous.");
                if (!string.IsNullOrWhiteSpace(buyerVat))
                {
                    var mappedRegistration = new XElement("TaxRegistrationId", new XAttribute("qualifyingId", "VAT"), buyerVat);
                    if (buyerRegistrations.Length == 1 && !XNode.DeepEquals(buyerRegistrations[0], mappedRegistration))
                        return Incomplete("The template buyer VAT identifier conflicts with the source or contains unsupported data.");
                    if (buyerRegistrations.Length == 0)
                    {
                        var companyIds = buyers[0].Elements("CompanyId").Take(2).ToArray();
                        if (companyIds.Length > 1) return Incomplete("The buyer VAT identifier insertion point is ambiguous.");
                        if (companyIds.Length == 1) companyIds[0].AddAfterSelf(mappedRegistration);
                        else buyers[0].AddFirst(mappedRegistration);
                    }
                }
                var buyerAddresses = buyers[0].Elements("PostalAddress").Take(2).ToArray();
                if (buyerAddresses.Length > 1 || buyerAddresses.Any(address => address.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                    address.Elements().Any(field => field.Name != XName.Get("CountryId")) ||
                    address.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))))
                    return Incomplete("The template buyer address contains ambiguous or unsupported data.");
                if (buyerAddresses.Length == 0)
                    buyers[0].Add(new XElement("PostalAddress", new XElement("CountryId", buyerCountry)));
                else
                {
                    var buyerCountries = buyerAddresses[0].Elements("CountryId").Take(2).ToArray();
                    if (buyerCountries.Length > 1 || buyerCountries.Any(country => country.HasElements ||
                        country.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || country.Value != buyerCountry))
                        return Incomplete("The template buyer country conflicts with the source or is ambiguous.");
                    if (buyerCountries.Length == 0) buyerAddresses[0].Add(new XElement("CountryId", buyerCountry));
                }
            }
            // BT-73/BT-74 map to the 1.4 invoice period TT-42/TT-43.
            // Do not infer either boundary from a different report period.
            var periods = target.Elements("InvoicePeriod").Take(2).ToArray();
            if (periods.Length > 1) return Incomplete("The template invoice period is ambiguous.");
            var periodStart = parsed.Document.PeriodStart;
            var periodEnd = parsed.Document.PeriodEnd;
            XElement? mappedPeriod = null;
            if (periodStart is not null || periodEnd is not null)
                mappedPeriod = new XElement("InvoicePeriod",
                    periodStart is DateOnly start ? new XElement("StartDate", start.ToString("yyyyMMdd", CultureInfo.InvariantCulture)) : null,
                    periodEnd is DateOnly end ? new XElement("EndDate", end.ToString("yyyyMMdd", CultureInfo.InvariantCulture)) : null);
            if (periods.Length == 1 && (mappedPeriod is null || !XNode.DeepEquals(periods[0], mappedPeriod)))
                return Incomplete("The template invoice period conflicts with the source or contains unsupported data.");
            if (periods.Length == 0 && mappedPeriod is not null)
            {
                // The period precedes document adjustments and monetary totals.
                var next = target.Elements("AllowanceCharge").FirstOrDefault() ?? totals[0];
                next.AddBeforeSelf(mappedPeriod);
            }
            // BT-63 and its source scheme map to TT-122/TT-40. The 1.4
            // group cannot retain the representative's name or address.
            var representatives = target.Elements("SellerTaxRepresentative").Take(2).ToArray();
            var sourceRepresentative = parsed.Document.TaxRepresentative;
            if (representatives.Length > 1 || (sourceRepresentative is null && representatives.Length != 0))
                return Incomplete("The seller tax representative is missing or ambiguous.");
            if (sourceRepresentative is not null)
            {
                if (string.IsNullOrWhiteSpace(sourceRepresentative.VatId) || sourceRepresentative.Name is not null || sourceRepresentative.Address is not null)
                    return Incomplete("The seller tax representative has missing or unrepresentable source fields.");
                var sourceRoot = FrenchBoundedXml.Load(invoice);
                XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                string scheme;
                XElement[] sourceIds;
                if (sourceRoot.Name == cii + "CrossIndustryInvoice")
                {
                    scheme = "VA";
                    sourceIds = sourceRoot.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "ApplicableHeaderTradeAgreement")
                        .Elements(ram + "SellerTaxRepresentativeTradeParty").Elements(ram + "SpecifiedTaxRegistration").Elements(ram + "ID")
                        .Where(id => (string?)id.Attribute("schemeID") == scheme).Take(2).ToArray();
                }
                else
                {
                    scheme = "VAT";
                    sourceIds = sourceRoot.Elements(cac + "TaxRepresentativeParty").Elements(cac + "PartyTaxScheme")
                        .Where(registration => registration.Elements(cac + "TaxScheme").Elements(cbc + "ID").Any(id => id.Value == scheme))
                        .Elements(cbc + "CompanyID").Take(2).ToArray();
                }
                if (sourceIds.Length != 1 || sourceIds[0].HasElements || sourceIds[0].Value != sourceRepresentative.VatId)
                    return Incomplete("The source tax representative VAT scheme or identifier is ambiguous.");
                var mappedRepresentative = new XElement("SellerTaxRepresentative", new XElement("TaxRegistrationId",
                    new XAttribute("schemeId", scheme), sourceRepresentative.VatId));
                if (representatives.Length == 1 && !XNode.DeepEquals(representatives[0], mappedRepresentative))
                    return Incomplete("The template tax representative conflicts with the source or contains unsupported data.");
                if (representatives.Length == 0)
                {
                    var followingRepresentative = target.Elements("Delivery").FirstOrDefault() ?? target.Elements("InvoicePeriod").FirstOrDefault() ??
                        target.Elements("AllowanceCharge").FirstOrDefault() ?? totals[0];
                    followingRepresentative.AddBeforeSelf(mappedRepresentative);
                }
            }
            // BT-72 and BT-75..80/165 map to the 1.4 delivery date and
            // address. The report has no slot for delivery party or location IDs.
            var deliveries = target.Elements("Delivery").Take(2).ToArray();
            var sourceDelivery = parsed.Document.Delivery;
            var sourceDeliveryDate = parsed.Document.DeliveryDate;
            if (deliveries.Length > 1 || (sourceDelivery is not null &&
                (sourceDelivery.Name is not null || sourceDelivery.LocationId is not null || sourceDelivery.LocationScheme is not null)))
                return Incomplete("The delivery groups or source delivery identity need explicit allocation.");
            XElement? mappedDelivery = null;
            if (sourceDeliveryDate is not null || sourceDelivery?.Address is not null)
            {
                mappedDelivery = new XElement("Delivery");
                if (sourceDeliveryDate is DateOnly deliveryDate)
                    mappedDelivery.Add(new XElement("Date", deliveryDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)));
                if (sourceDelivery?.Address is { } sourceAddress)
                {
                    var mappedAddress = new XElement("Location");
                    void AddAddress(string name, string? value) { if (value is not null) mappedAddress.Add(new XElement(name, value)); }
                    AddAddress("LineOne", sourceAddress.Street);
                    AddAddress("LineTwo", sourceAddress.AdditionalStreet);
                    AddAddress("LineThree", sourceAddress.ThirdAddressLine);
                    AddAddress("CityName", sourceAddress.City);
                    AddAddress("PostalZone", sourceAddress.PostalCode);
                    AddAddress("CountrySubentity", sourceAddress.Region);
                    AddAddress("CountryId", sourceAddress.CountryCode);
                    if (!mappedAddress.HasElements) return Incomplete("The source delivery address is empty or ambiguous.");
                    mappedDelivery.Add(mappedAddress);
                }
            }
            if (deliveries.Length == 1 && (mappedDelivery is null || !XNode.DeepEquals(deliveries[0], mappedDelivery)))
                return Incomplete("The template delivery conflicts with the source or contains unsupported data.");
            if (deliveries.Length == 0 && mappedDelivery is not null)
            {
                var next = target.Elements("InvoicePeriod").FirstOrDefault() ?? target.Elements("AllowanceCharge").FirstOrDefault() ?? totals[0];
                next.AddBeforeSelf(mappedDelivery);
            }
            // BT-92/95/96 and BT-99/102/103 map to 1.4 document
            // AllowanceCharge fields. Basis, rate and reason details have no
            // destination in this group and must not be silently discarded.
            var sourceAdjustments = parsed.Document.Adjustments;
            if (sourceAdjustments.Count > 10000) return Incomplete("The document adjustment count exceeds the limit.");
            var mappedAdjustments = new List<XElement>(sourceAdjustments.Count);
            foreach (var adjustment in sourceAdjustments)
            {
                if (adjustment is null || adjustment.IsCharge is null || adjustment.Amount is null ||
                    adjustment.BaseAmount is not null || adjustment.Percent is not null || adjustment.ReasonCode is not null || adjustment.Reason is not null ||
                    (adjustment.TaxCategoryCode is null && (adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)) ||
                    (adjustment.TaxCategoryCode is not null && adjustment.TaxSchemeCode != "VAT"))
                    return Incomplete("A document adjustment is ambiguous or has unrepresentable source details.");
                var mappedAdjustment = new XElement("AllowanceCharge",
                    new XAttribute("ChargeIndicator", adjustment.IsCharge.Value ? "true" : "false"),
                    new XElement("Amount", adjustment.Amount.Value.ToString("0.############################", CultureInfo.InvariantCulture)));
                if (adjustment.TaxCategoryCode is not null) mappedAdjustment.Add(new XElement("TaxCategoryCode", adjustment.TaxCategoryCode));
                if (adjustment.TaxPercent is decimal rate) mappedAdjustment.Add(new XElement("TaxPercent", rate.ToString("0.############################", CultureInfo.InvariantCulture)));
                mappedAdjustments.Add(mappedAdjustment);
            }
            var suppliedAdjustments = target.Elements("AllowanceCharge").Take(10001).ToArray();
            if (suppliedAdjustments.Length > 0 && (suppliedAdjustments.Length != mappedAdjustments.Count ||
                !suppliedAdjustments.Zip(mappedAdjustments).All(pair => XNode.DeepEquals(pair.First, pair.Second))))
                return Incomplete("The template document adjustments conflict with the source or contain unsupported data.");
            if (suppliedAdjustments.Length == 0 && mappedAdjustments.Count != 0) totals[0].AddBeforeSelf(mappedAdjustments);
            var sourceTotals = parsed.Document.Totals;
            if (sourceTotals?.TaxExclusiveAmount is not decimal net)
                return Incomplete("The source invoice has no unambiguous tax-exclusive total.");
            // TT-52 requires EUR: BT-110 applies to EUR invoices, while BT-111
            // is required when the invoice currency differs from EUR.
            decimal? vat = parsed.Document.CurrencyCode == "EUR" ? sourceTotals.TaxAmount :
                parsed.Document.TaxAccountingCurrencyCode == "EUR" ? parsed.Document.TaxAccountingAmount : null;
            if (vat is null) return Incomplete("An unambiguous EUR invoice VAT total is required.");
            var mappedTotal = new XElement("MonetaryTotal",
                new XElement("TaxExclusiveAmount", net.ToString("0.############################", CultureInfo.InvariantCulture)),
                new XElement("TaxAmount", new XAttribute("CurrencyCode", "EUR"), vat.Value.ToString("0.############################", CultureInfo.InvariantCulture)));
            // A supplied total is accepted only when it exactly matches the
            // source projection; never overwrite unknown or conflicting data.
            if (totals[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                totals[0].Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                return Incomplete("The template monetary total contains unsupported data.");
            if (totals[0].HasElements && !XNode.DeepEquals(totals[0], mappedTotal))
                return Incomplete("The template monetary total conflicts with the source projection or contains unsupported data.");
            totals[0].ReplaceWith(mappedTotal);
            // Flux 10.1 places VAT subtotals after MonetaryTotal and before Line.
            mappedTotal.AddAfterSelf(projection.TaxSubTotals.Select(XElement.Parse));
            // BT-129/BT-130 map to TT-62/TT-63. An explicit caller
            // attestation may bind source lines to template positions; otherwise
            // retain the conservative order and distinct-name requirement.
            var sourceLines = parsed.Document.Lines;
            var templateLines = target.Elements("Line").Take(10001).ToArray();
            if (sourceLines.Count > 10000 || templateLines.Length != sourceLines.Count ||
                sourceLines.Any(line => line is null || string.IsNullOrWhiteSpace(line.Description)))
                return Incomplete("The source and template lines cannot be bound unambiguously.");
            var lineBindings = binding.LineBindings;
            if (lineBindings is null)
            {
                if (sourceLines.Select(line => line.Description).Distinct(StringComparer.Ordinal).Count() != sourceLines.Count)
                    return Incomplete("The source and template lines cannot be bound unambiguously.");
            }
            else
            {
                if (lineBindings.Count != sourceLines.Count) return Incomplete("The caller line binding is incomplete.");
                var ordered = new XElement[sourceLines.Count];
                var used = new HashSet<int>();
                for (var index = 0; index < sourceLines.Count; index++)
                {
                    if (!lineBindings.TryGetValue(index, out var templateIndex) || templateIndex < 0 || templateIndex >= templateLines.Length || !used.Add(templateIndex))
                        return Incomplete("The caller line binding is ambiguous or invalid.");
                    ordered[index] = templateLines[templateIndex];
                }
                templateLines = ordered;
            }
            // BT-153 maps to mandatory TT-76. Multiple missing names require
            // the explicit hash-bound occurrence attestation above.
            if (lineBindings is not null || sourceLines.Count == 1)
            {
                for (var index = 0; index < sourceLines.Count; index++)
                {
                    var products = templateLines[index].Elements("Product").Take(2).ToArray();
                    if (products.Length > 1) return Incomplete("The template line product is ambiguous.");
                    if (products.Length == 0)
                        templateLines[index].Add(new XElement("Product", new XElement("Name", sourceLines[index].Description)));
                    else if (!products[0].Elements("Name").Any())
                    {
                        if (products[0].HasElements || products[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                            products[0].Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                            return Incomplete("The template product contains unsupported data.");
                        products[0].Add(new XElement("Name", sourceLines[index].Description));
                    }
                }
            }
            for (var index = 0; index < sourceLines.Count; index++)
            {
                var sourceLine = sourceLines[index];
                var templateLine = templateLines[index];
                var names = templateLine.Elements("Product").Elements("Name").Take(2).ToArray();
                var quantities = templateLine.Elements("BilledQuantity").Take(2).ToArray();
                if (names.Length != 1 || names[0].HasElements || names[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                    names[0].Value != sourceLine.Description || quantities.Length > 1 ||
                    (sourceLine.Quantity is null && (sourceLine.UnitCode is not null || quantities.Length != 0)) ||
                    (sourceLine.UnitCode is not null && string.IsNullOrWhiteSpace(sourceLine.UnitCode)))
                    return Incomplete("A report line product or quantity is missing, conflicting or ambiguous.");
                if (sourceLine.Quantity is decimal quantity)
                {
                    var mappedQuantity = new XElement("BilledQuantity",
                        sourceLine.UnitCode is null ? null : new XAttribute("UnitCode", sourceLine.UnitCode),
                        quantity.ToString("0.############################", CultureInfo.InvariantCulture));
                    if (quantities.Length == 1 && !XNode.DeepEquals(quantities[0], mappedQuantity))
                        return Incomplete("A template line quantity conflicts with the source or contains unsupported data.");
                    if (quantities.Length == 0)
                    {
                        var following = templateLine.Elements().FirstOrDefault(field => field.Name == XName.Get("ReferencedDocument") ||
                            field.Name == XName.Get("Delivery") || field.Name == XName.Get("InvoicePeriod") ||
                            field.Name == XName.Get("AllowanceCharge") || field.Name == XName.Get("Price") || field.Name == XName.Get("Product"));
                        if (following is null) return Incomplete("The report line quantity insertion point is ambiguous.");
                        following.AddBeforeSelf(mappedQuantity);
                    }
                }
            }
            // BT-127 maps to TT-61-1; the 1.4 UBL extension subject maps to
            // TT-61-0. Multiple notes and qualified CII notes need separate binding.
            var lineNoteRoot = FrenchBoundedXml.Load(invoice);
            XNamespace noteCac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace noteCbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XNamespace noteCii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace noteRam = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            var ublNotes = parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote;
            var rawNoteLines = ublNotes ? lineNoteRoot.Elements(noteCac + (parsed.Document.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine")).ToArray() :
                lineNoteRoot.Elements(noteCii + "SupplyChainTradeTransaction").Elements(noteRam + "IncludedSupplyChainTradeLineItem").ToArray();
            if (rawNoteLines.Length != sourceLines.Count) return Incomplete("The source line note positions are ambiguous.");
            for (var index = 0; index < sourceLines.Count; index++)
            {
                var rawNotes = ublNotes ? rawNoteLines[index].Elements(noteCbc + "Note").Take(2).ToArray() :
                    rawNoteLines[index].Elements(noteRam + "AssociatedDocumentLineDocument").Elements(noteRam + "IncludedNote").Take(2).ToArray();
                var templateLineNotes = templateLines[index].Elements("Note").Take(2).ToArray();
                if (rawNotes.Length > 1 || templateLineNotes.Length > 1 ||
                    (rawNotes.Length == 0 && templateLineNotes.Length != 0))
                    return Incomplete("A line note needs unsupported occurrence or subject binding.");
                if (rawNotes.Length == 0) continue;
                var rawNote = rawNotes[0];
                XElement content;
                if (ublNotes) content = rawNote;
                else
                {
                    var contents = rawNote.Elements(noteRam + "Content").Take(2).ToArray();
                    if (rawNote.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                        rawNote.Elements().Any(field => field.Name != noteRam + "Content") ||
                        rawNote.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) || contents.Length != 1)
                        return Incomplete("A CII line note has unsupported or ambiguous subject metadata.");
                    content = contents[0];
                }
                if (content.HasElements || content.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                    string.IsNullOrWhiteSpace(content.Value))
                    return Incomplete("A source line note has unsupported or ambiguous subject metadata.");
                string? noteSubject = null;
                var noteComment = content.Value;
                // The published UBL mapping places EXT-FR-FE-183 between
                // leading # delimiters. Preserve the code, without claiming
                // membership in an unverified UNTDID 4451 list.
                if (ublNotes && noteComment.Length >= 5 && noteComment[0] == '#' && noteComment[4] == '#')
                {
                    var candidate = noteComment.Substring(1, 3);
                    if (!candidate.All(character => character is >= 'A' and <= 'Z' or >= '0' and <= '9'))
                        return Incomplete("A UBL line note subject has an unsupported format.");
                    noteSubject = candidate;
                    noteComment = noteComment[5..];
                    if (string.IsNullOrWhiteSpace(noteComment)) return Incomplete("A UBL line note has no content after its subject.");
                }
                var mappedLineNote = new XElement("Note", noteSubject is null ? null : new XElement("Code", noteSubject),
                    new XElement("Comment", noteComment));
                if (templateLineNotes.Length == 1 && !XNode.DeepEquals(templateLineNotes[0], mappedLineNote))
                    return Incomplete("A template line note conflicts with the source or contains unsupported data.");
                if (templateLineNotes.Length == 0) templateLines[index].AddFirst(mappedLineNote);
            }
            // BT-134/135 map to line period TT-65/66. The preceding line
            // checks bind each source line to its distinct template product.
            for (var index = 0; index < sourceLines.Count; index++)
            {
                var sourceLine = sourceLines[index];
                var templateLine = templateLines[index];
                var linePeriods = templateLine.Elements("InvoicePeriod").Take(2).ToArray();
                if (linePeriods.Length > 1) return Incomplete("The template line period is ambiguous.");
                XElement? mappedLinePeriod = null;
                if (sourceLine.PeriodStart is not null || sourceLine.PeriodEnd is not null)
                    mappedLinePeriod = new XElement("InvoicePeriod",
                        sourceLine.PeriodStart is DateOnly start ? new XElement("StartDate", start.ToString("yyyyMMdd", CultureInfo.InvariantCulture)) : null,
                        sourceLine.PeriodEnd is DateOnly end ? new XElement("EndDate", end.ToString("yyyyMMdd", CultureInfo.InvariantCulture)) : null);
                if (linePeriods.Length == 1 && (mappedLinePeriod is null || !XNode.DeepEquals(linePeriods[0], mappedLinePeriod)))
                    return Incomplete("The template line period conflicts with the source or contains unsupported data.");
                if (linePeriods.Length == 0 && mappedLinePeriod is not null)
                {
                    var following = templateLine.Elements().FirstOrDefault(field => field.Name == XName.Get("AllowanceCharge") ||
                        field.Name == XName.Get("Price") || field.Name == XName.Get("Product"));
                    if (following is null) return Incomplete("The line period insertion point is ambiguous.");
                    following.AddBeforeSelf(mappedLinePeriod);
                }
            }
            // BT-136/141 map to line allowance/charge amounts TT-67/68.
            // Reasons, calculation bases and tax metadata have no target slot.
            var lineAdjustmentCount = 0;
            for (var index = 0; index < sourceLines.Count; index++)
            {
                var lineAdjustments = sourceLines[index].Adjustments ?? [];
                lineAdjustmentCount += lineAdjustments.Count;
                if (lineAdjustmentCount > 10000) return Incomplete("The line adjustment count exceeds the limit.");
                var mappedLineAdjustments = new List<XElement>(lineAdjustments.Count);
                foreach (var adjustment in lineAdjustments)
                {
                    if (adjustment is null || adjustment.IsCharge is null || adjustment.Amount is null || adjustment.BaseAmount is not null ||
                        adjustment.Percent is not null || adjustment.ReasonCode is not null || adjustment.Reason is not null ||
                        adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
                        return Incomplete("A line adjustment is ambiguous or has unrepresentable source details.");
                    mappedLineAdjustments.Add(new XElement("AllowanceCharge",
                        new XAttribute("ChargeIndicator", adjustment.IsCharge.Value ? "true" : "false"),
                        new XElement("Amount", adjustment.Amount.Value.ToString("0.############################", CultureInfo.InvariantCulture))));
                }
                var supplied = templateLines[index].Elements("AllowanceCharge").Take(10001).ToArray();
                if (supplied.Length > 0 && (supplied.Length != mappedLineAdjustments.Count ||
                    !supplied.Zip(mappedLineAdjustments).All(pair => XNode.DeepEquals(pair.First, pair.Second))))
                    return Incomplete("The template line adjustments conflict with the source or contain unsupported data.");
                if (supplied.Length == 0 && mappedLineAdjustments.Count != 0)
                {
                    var following = templateLines[index].Elements().FirstOrDefault(field => field.Name == XName.Get("Price") || field.Name == XName.Get("Product"));
                    if (following is null) return Incomplete("The line adjustment insertion point is ambiguous.");
                    following.AddBeforeSelf(mappedLineAdjustments);
                }
            }
            // BT-146/147/148 map to the 1.4 per-unit fields TT-69/70/71.
            // Convert an explicit price basis only when the result is exact.
            var priceLines = sourceLines;
            var priceTemplates = templateLines;
            for (var index = 0; index < priceLines.Count; index++)
            {
                var line = priceLines[index];
                var templateLine = priceTemplates[index];
                var products = templateLine.Elements("Product").Take(2).ToArray();
                var names = products.Elements("Name").Take(2).ToArray();
                var prices = templateLine.Elements("Price").Take(2).ToArray();
                if (products.Length != 1 || names.Length != 1 || names[0].HasElements ||
                    names[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) || names[0].Value != line.Description ||
                    prices.Length > 1 || line.UnitPrice is null || line.SuppressNetPriceBase ||
                    (!line.HasSeparateGrossPriceBase && (line.GrossPriceBaseQuantity is not null || line.GrossPriceBaseUnitCode is not null)) ||
                    (line.PriceBaseUnitCode is not null && line.PriceBaseUnitCode != line.UnitCode) ||
                    (line.GrossPriceBaseUnitCode is not null && line.GrossPriceBaseUnitCode != line.UnitCode))
                    return Incomplete("A source price, price basis or template line binding is unsupported or ambiguous.");
                var netBasis = line.PriceBaseQuantity ?? 1m;
                var grossBasis = line.HasSeparateGrossPriceBase ? line.GrossPriceBaseQuantity ?? 1m : netBasis;
                if (!TryExactUnitPrice(line.UnitPrice.Value, netBasis, out var netUnit))
                    return Incomplete("The source net price cannot be represented exactly per unit in 1.4.");
                var mappedPrice = new XElement("Price", new XElement("PriceAmount", netUnit.ToString("0.############################", CultureInfo.InvariantCulture)));
                if (line.PriceDiscountAmount is decimal discount)
                {
                    if (!TryExactUnitPrice(discount, grossBasis, out var discountUnit))
                        return Incomplete("The source price discount cannot be represented exactly per unit in 1.4.");
                    mappedPrice.Add(new XElement("AllowanceChargeAmount", discountUnit.ToString("0.############################", CultureInfo.InvariantCulture)));
                }
                if (line.GrossUnitPrice is decimal gross)
                {
                    if (!TryExactUnitPrice(gross, grossBasis, out var grossUnit))
                        return Incomplete("The source gross price cannot be represented exactly per unit in 1.4.");
                    mappedPrice.Add(new XElement("AllowanceChargeBaseAmount", grossUnit.ToString("0.############################", CultureInfo.InvariantCulture)));
                }
                if (prices.Length == 1 && !PriceMatches(prices[0], mappedPrice))
                    return Incomplete("A template line price conflicts with the source or contains unsupported data.");
                if (prices.Length == 0) products[0].AddBeforeSelf(mappedPrice);
            }
            var bytes = FrenchReporting15DocumentBuilder.SerializeBounded(root, limits);
            var assessment = package.Check(bytes, limits);
            if (!assessment.SchemaChecked || !assessment.RulesChecked || assessment.Outcome == "rejected")
                return new(null, assessment, assessment.Issues);
            // The original package deliberately returns incomplete when external
            // facts remain open; preserve its assessment alongside the candidate.
            return new(bytes, assessment, assessment.Issues);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException)
        {
            return Incomplete("The source-bound report could not be constructed without ambiguity.");
        }
    }

    internal static bool PriceMatches(XElement supplied, XElement expected)
    {
        if (supplied.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
            supplied.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value))) return false;
        var actualFields = supplied.Elements().ToArray();
        var expectedFields = expected.Elements().ToArray();
        if (actualFields.Length != expectedFields.Length) return false;
        for (var index = 0; index < actualFields.Length; index++)
        {
            var actual = actualFields[index];
            if (actual.Name != expectedFields[index].Name || actual.HasElements ||
                actual.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration)) return false;
            try
            {
                if (FrenchReportingExactDecimal.Parse(actual.Value.Trim(' ', '\t', '\r', '\n')) !=
                    FrenchReportingExactDecimal.Parse(expectedFields[index].Value)) return false;
            }
            catch (InvalidDataException) { return false; }
        }
        return true;
    }

    internal static bool TryExactUnitPrice(decimal amount, decimal basis, out decimal unitPrice)
    {
        unitPrice = 0m;
        if (basis <= 0m || amount < 0m) return false;
        try
        {
            unitPrice = amount / basis;
            // G1.16 permits at most six fractional positions. Multiplication
            // detects inexact decimal division without selecting a rounding rule.
            return decimal.Round(unitPrice, 6) == unitPrice && checked(unitPrice * basis) == amount;
        }
        catch (OverflowException) { return false; }
    }

    private static bool MatchesOutsideEuIdentifier(string identifier, string? country, string? legalName)
    {
        if (country is not { Length: 2 } || country == "FR" || country.Any(character => character is < 'A' or > 'Z') ||
            string.IsNullOrWhiteSpace(legalName)) return false;
        // Count Unicode scalar values so a supplementary character is not split.
        var namePrefix = string.Concat(legalName.EnumerateRunes().Take(16).Select(rune => rune.ToString()));
        return string.Equals(identifier, country + namePrefix, StringComparison.Ordinal);
    }

    private static FrenchReporting14VatConstructionResult Incomplete(string message) =>
        new(null, null, [new Issue("france-invoice-reporting-1.4", "information", message)]);
}
