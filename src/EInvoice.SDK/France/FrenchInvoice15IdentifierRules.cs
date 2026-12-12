// Checks invoice and preceding-invoice identifiers in their mapped French fields.
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FR-01 and BR-FR-02 on current and mapped preceding invoice identifiers.</summary>
public static class FrenchInvoice15IdentifierRules
{
    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var complete = true;
            var issues = new List<Issue>();
            void Assess(IEnumerable<XElement> candidates)
            {
                var values = candidates.Take(2).ToArray();
                if (values.Length > 1 || values.Any(value => value.HasElements)) { complete = false; return; }
                if (values.Length == 0) return; // Presence is checked separately.
                var id = values[0].Value;
                if (FrenchBoundedXml.ExceedsCharacterLimit(id, 35))
                    issues.Add(new Issue("france-invoice-1.5", "error", "An invoice identifier exceeds 35 characters.", "BR-FR-01"));
                if (id.Length == 0 || id.Any(c => !(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '+' or '_' or '/')))
                    issues.Add(new Issue("france-invoice-1.5", "error", "An invoice identifier contains unsupported characters.", "BR-FR-02"));
            }
            IEnumerable<XElement> references;
            XName identifier;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var documents = root.Elements(cii + "ExchangedDocument").Take(2).ToArray();
                if (documents.Length > 1) complete = false;
                else Assess(documents.Elements(ram + "ID"));
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length > 1) { complete = false; references = []; }
                else
                {
                    var settlements = transactions.Elements(ram + "ApplicableHeaderTradeSettlement")
                        .Concat(transactions.Elements(ram + "IncludedSupplyChainTradeLineItem").Elements(ram + "SpecifiedLineTradeSettlement"));
                    references = settlements.Elements(ram + "InvoiceReferencedDocument");
                }
                identifier = ram + "IssuerAssignedID";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                Assess(root.Elements(cbc + "ID"));
                references = new[] { root }.Concat(root.Elements(root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine"))
                    .SelectMany(parent => parent.Elements(cac + "BillingReference"))
                    .SelectMany(reference =>
                    {
                        var documents = reference.Elements(cac + "InvoiceDocumentReference").Take(2).ToArray();
                        if (documents.Length <= 1) return documents;
                        complete = false;
                        return Array.Empty<XElement>();
                    });
                identifier = cbc + "ID";
            }
            else return Incomplete();
            var count = 0;
            foreach (var reference in references)
            {
                if (++count > 10000 || issues.Count >= 998) { complete = false; break; }
                Assess(reference.Elements(identifier));
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "One or more invoice identifiers could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false,
        [new Issue("france-invoice-1.5", "information", "Invoice identifiers could not be assessed unambiguously.")]);
}
