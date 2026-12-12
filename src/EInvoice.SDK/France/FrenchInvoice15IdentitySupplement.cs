// Checks the French document type and invoicing framework in UBL and CII.

using System.Xml;
using System.Xml.Linq;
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
        var identifierCheck = FrenchInvoice15IdentifierRules.Check(xml);
        var typeCheck = FrenchInvoice15DocumentTypeRules.Check(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            IEnumerable<XElement> types, processes, identifiers, issueDates, profileIds, currencies;
            var issueStructureAmbiguous = false;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                types = root.Elements(cii + "ExchangedDocument").SelectMany(x => x.Elements(ram + "TypeCode"));
                identifiers = root.Elements(cii + "ExchangedDocument").SelectMany(x => x.Elements(ram + "ID"));
                XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
                issueDates = root.Elements(cii + "ExchangedDocument").SelectMany(x => x.Elements(ram + "IssueDateTime")).SelectMany(x => x.Elements().Where(e => e.Name == udt + "DateTimeString" || e.Name == udt + "DateTime"));
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                var wrappers = documents.SelectMany(d => d.Elements(ram + "IssueDateTime")).Take(2).ToArray();
                issueStructureAmbiguous = documents.Length > 1 || wrappers.Length > 1 || wrappers.Any(w =>
                {
                    var children = w.Elements().Take(2).ToArray();
                    return children.Length != 1 || (children[0].Name != udt + "DateTimeString" && children[0].Name != udt + "DateTime");
                });
                processes = root.Elements(cii + "ExchangedDocumentContext").SelectMany(x => x.Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter")).SelectMany(x => x.Elements(ram + "ID"));
                profileIds = root.Elements(cii + "ExchangedDocumentContext").SelectMany(x => x.Elements(ram + "GuidelineSpecifiedDocumentContextParameter")).SelectMany(x => x.Elements(ram + "ID"));
                currencies = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(x => x.Elements(ram + "ApplicableHeaderTradeSettlement")).SelectMany(x => x.Elements(ram + "InvoiceCurrencyCode"));
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                types = root.Elements(cbc + (root.Name.LocalName == "Invoice" ? "InvoiceTypeCode" : "CreditNoteTypeCode"));
                identifiers = root.Elements(cbc + "ID");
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
            {
                var independent = identifierCheck.Issues.Concat(typeCheck.Issues).ToList();
                if (!issueStructureAmbiguous && (dateValues.Length == 0 ||
                    (dateValues.Length == 1 && !dateValues[0].HasElements && string.IsNullOrWhiteSpace(dateValues[0].Value))))
                    independent.Add(new Issue("france-invoice-1.5", "error", "An invoice issue date is required.", "BR-03"));
                if (!issueStructureAmbiguous && dateValues.Length == 1 && FrenchInvoice15DateSupplement.TryReadYear(dateValues[0], root.Name == cii + "CrossIndustryInvoice", out var issueYear) &&
                    issueYear is (< 2000 or > 2099))
                    independent.Add(new Issue("france-invoice-1.5", "error", "Invoice issue year must be between 2000 and 2099.", "BR-FR-03"));
                independent.Add(new Issue("france-invoice-1.5", "information", "French invoice identity could not be checked."));
                return new(false, independent.AsReadOnly());
            }
            var issues = identifierCheck.Issues.Concat(typeCheck.Issues).ToList();
            var complete = identifierCheck.Complete && typeCheck.Complete && !issueStructureAmbiguous;
            if (issueStructureAmbiguous)
                issues.Add(new Issue("france-invoice-1.5", "information", "Invoice issue date structure is ambiguous."));
            if (profileValues.Length == 0 || string.IsNullOrWhiteSpace(profileValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice specification identifier is required.", "BR-01"));
            if (currencyValues.Length == 0 || string.IsNullOrWhiteSpace(currencyValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice currency is required.", "BR-05"));
            if (identifierValues.Length == 0 || string.IsNullOrWhiteSpace(identifierValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice number is required.", "BR-02"));
            if (!issueStructureAmbiguous && (dateValues.Length == 0 || string.IsNullOrWhiteSpace(dateValues[0].Value)))
                issues.Add(new Issue("france-invoice-1.5", "error", "An invoice issue date is required.", "BR-03"));
            if (dateValues.Length == 1 && !string.IsNullOrWhiteSpace(dateValues[0].Value))
            {
                var ciiDate = root.Name == cii + "CrossIndustryInvoice";
                var readable = FrenchInvoice15DateSupplement.TryReadYear(dateValues[0], ciiDate, out var year);
                if (!readable || (ciiDate && dateValues[0].Name.LocalName == "DateTimeString" && (string?)dateValues[0].Attribute("format") != "102"))
                {
                    complete = false;
                    issues.Add(new Issue("france-invoice-1.5", "information", "Invoice date cannot be checked completely."));
                }
                if (!issueStructureAmbiguous && readable && year is (< 2000 or > 2099))
                    issues.Add(new Issue("france-invoice-1.5", "error", "Invoice issue year must be between 2000 and 2099.", "BR-FR-03"));
            }
            if (processValues.Length != 1 || !Frameworks.Contains(processValues[0].Value))
                issues.Add(new Issue("france-invoice-1.5", "error", "A permitted French invoicing framework is required.", "BR-FR-08"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, identifierCheck.Issues.Concat(typeCheck.Issues).Concat([new Issue("france-invoice-1.5", "information", "French invoice identity could not be checked.")]).ToArray());
        }
    }
}
