// Checks the French document type and invoicing framework in UBL and CII.

using System.Xml;
using System.Xml.Linq;
using System.Globalization;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks French invoice document-type and invoicing-framework codes.</summary>
public static class FrenchInvoice15IdentitySupplement
{
    private static readonly HashSet<string> DocumentTypes = new(StringComparer.Ordinal)
        { "380", "389", "393", "501", "386", "500", "384", "471", "472", "473", "261", "262", "381", "396", "502", "503" };
    private static readonly HashSet<string> Frameworks = new(StringComparer.Ordinal)
        { "B1", "S1", "M1", "B2", "S2", "M2", "S3", "B4", "S4", "M4", "S5", "S6", "B7", "S7", "B8", "S8", "M8", "B9", "S9", "M9" };

    internal static bool IsSupportedDocumentType(string type) => DocumentTypes.Contains(type);
    internal static bool IsSupportedFramework(string framework) => Frameworks.Contains(framework);

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            IEnumerable<XElement> types, processes, identifiers, issueDates, priorIdentifiers, priorTypes, profileIds, currencies;
            var priorTypeAmbiguous = false;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                types = root.Elements(cii + "ExchangedDocument").SelectMany(x => x.Elements(ram + "TypeCode"));
                identifiers = root.Elements(cii + "ExchangedDocument").SelectMany(x => x.Elements(ram + "ID"));
                priorIdentifiers = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(x => x.Elements(ram + "ApplicableHeaderTradeSettlement"))
                    .Concat(root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(x => x.Elements(ram + "IncludedSupplyChainTradeLineItem"))
                        .SelectMany(x => x.Elements(ram + "SpecifiedLineTradeSettlement")))
                    .SelectMany(x => x.Elements(ram + "InvoiceReferencedDocument")).SelectMany(x => x.Elements(ram + "IssuerAssignedID"));
                priorTypes = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(x => x.Elements(ram + "ApplicableHeaderTradeSettlement"))
                    .Concat(root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(x => x.Elements(ram + "IncludedSupplyChainTradeLineItem"))
                        .SelectMany(x => x.Elements(ram + "SpecifiedLineTradeSettlement")))
                    .SelectMany(x => x.Elements(ram + "InvoiceReferencedDocument")).SelectMany(x => x.Elements(ram + "TypeCode"));
                XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
                issueDates = root.Elements(cii + "ExchangedDocument").SelectMany(x => x.Elements(ram + "IssueDateTime")).SelectMany(x => x.Elements(udt + "DateTimeString"));
                processes = root.Elements(cii + "ExchangedDocumentContext").SelectMany(x => x.Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter")).SelectMany(x => x.Elements(ram + "ID"));
                profileIds = root.Elements(cii + "ExchangedDocumentContext").SelectMany(x => x.Elements(ram + "GuidelineSpecifiedDocumentContextParameter")).SelectMany(x => x.Elements(ram + "ID"));
                currencies = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(x => x.Elements(ram + "ApplicableHeaderTradeSettlement")).SelectMany(x => x.Elements(ram + "InvoiceCurrencyCode"));
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                types = root.Elements(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
                identifiers = root.Elements(cbc + "ID");
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                priorIdentifiers = new[] { root }.Concat(root.Elements().Where(x => x.Name == cac + "InvoiceLine" || x.Name == cac + "CreditNoteLine"))
                    .SelectMany(x => x.Elements(cac + "BillingReference")).SelectMany(x => x.Elements(cac + "InvoiceDocumentReference"))
                    .SelectMany(x => x.Elements(cbc + "ID"));
                var invoiceId = (string?)root.Element(cbc + "ID");
                var priorReferences = new[] { root }.Concat(root.Elements().Where(x => x.Name == cac + "InvoiceLine" || x.Name == cac + "CreditNoteLine"))
                    .SelectMany(x => x.Elements(cac + "BillingReference")).SelectMany(x => x.Elements(cac + "InvoiceDocumentReference"))
                    .ToArray();
                bool HasGroupMetadata(XElement reference) => reference.Element(cbc + "DocumentStatusCode") is not null ||
                    reference.Parent?.Element(cac + "BillingReferenceLine")?.Element(cbc + "ID") is not null;
                priorTypeAmbiguous = string.IsNullOrWhiteSpace(invoiceId) && priorReferences.Any(HasGroupMetadata);
                priorTypes = priorReferences
                    .Where(reference => !(HasGroupMetadata(reference) && (string.IsNullOrWhiteSpace(invoiceId) || (string?)reference.Element(cbc + "ID") == invoiceId)))
                    .SelectMany(reference => reference.Elements(cbc + "DocumentTypeCode"));
                issueDates = root.Elements(cbc + "IssueDate");
                processes = root.Elements(cbc + "ProfileID");
                profileIds = root.Elements(cbc + "CustomizationID");
                currencies = root.Elements(cbc + "DocumentCurrencyCode");
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            var typeValues = types.Take(2).ToArray();
            var processValues = processes.Take(2).ToArray();
            var identifierValues = identifiers.Take(2).ToArray();
            var dateValues = issueDates.Take(2).ToArray();
            var profileValues = profileIds.Take(2).ToArray();
            var currencyValues = currencies.Take(2).ToArray();
            if (typeValues.Length > 1 || processValues.Length > 1 || identifierValues.Length > 1 || dateValues.Length > 1 || profileValues.Length > 1 || currencyValues.Length > 1 || typeValues.Any(x => x.HasElements) || processValues.Any(x => x.HasElements) || identifierValues.Any(x => x.HasElements) || dateValues.Any(x => x.HasElements) || profileValues.Any(x => x.HasElements) || currencyValues.Any(x => x.HasElements))
                throw new InvalidDataException("Ambiguous invoice identity.");
            var issues = new List<Issue>();
            var complete = !priorTypeAmbiguous;
            if (priorTypeAmbiguous)
                issues.Add(new Issue("france-invoice-1.5", "information", "A line reference type cannot be bound without the invoice identifier."));
            if (profileValues.Length == 0 || string.IsNullOrWhiteSpace(profileValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice specification identifier is required.", "BR-01"));
            if (currencyValues.Length == 0 || string.IsNullOrWhiteSpace(currencyValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice currency is required.", "BR-05"));
            if (identifierValues.Length == 0 || string.IsNullOrWhiteSpace(identifierValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice number is required.", "BR-02"));
            if (dateValues.Length == 0 || string.IsNullOrWhiteSpace(dateValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice issue date is required.", "BR-03"));
            if (priorIdentifiers.Any(id => FrenchBoundedXml.ExceedsCharacterLimit(id.Value, 35)))
                issues.Add(new Issue("france-invoice-1.5", "error", "A preceding invoice identifier exceeds 35 characters.", "BR-FR-01"));
            if (priorIdentifiers.Any(id => id.Value.Length == 0 || id.Value.Any(c =>
                !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '+' or '_' or '/'))))
                issues.Add(new Issue("france-invoice-1.5", "error", "A preceding invoice identifier contains unsupported characters.", "BR-FR-02"));
            if (dateValues.Length == 1 && !string.IsNullOrWhiteSpace(dateValues[0].Value))
            {
                var ciiDate = root.Name == cii + "CrossIndustryInvoice";
                if ((ciiDate && (string?)dateValues[0].Attribute("format") != "102") ||
                    !DateOnly.TryParseExact(dateValues[0].Value, ciiDate ? "yyyyMMdd" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    complete = false;
                    issues.Add(new Issue("france-invoice-1.5", "information", "Invoice date cannot be checked."));
                }
                else if (date.Year is < 2000 or > 2099)
                    issues.Add(new Issue("france-invoice-1.5", "error", "Invoice issue year must be between 2000 and 2099.", "BR-FR-03"));
            }
            if (identifierValues.Length == 1)
            {
                var id = identifierValues[0].Value;
                if (FrenchBoundedXml.ExceedsCharacterLimit(id, 35))
                    issues.Add(new Issue("france-invoice-1.5", "error", "Invoice identifier exceeds 35 characters.", "BR-FR-01"));
                if (id.Length == 0 || id.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '+' or '_' or '/')))
                    issues.Add(new Issue("france-invoice-1.5", "error", "Invoice identifier contains unsupported characters.", "BR-FR-02"));
            }
            if (typeValues.Length != 1 || !DocumentTypes.Contains(typeValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "Invoice document type is not permitted by the French profile.", "BR-FR-04"));
            if (priorTypes.Any(value => value.HasElements || !DocumentTypes.Contains(value.Value)))
                issues.Add(new Issue("france-invoice-1.5", "error", "A preceding invoice document type is not permitted by the French profile.", "BR-FR-04"));
            if (processValues.Length != 1 || !Frameworks.Contains(processValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "A permitted French invoicing framework is required.", "BR-FR-08"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "French invoice identity could not be checked.")]);
        }
    }
}
