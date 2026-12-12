using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using EInvoice.SDK.France;
using EInvoice.SDK.Invoices;

namespace SmokeCases.France;

internal static class FrenchGroupedCiiVatBuyerCases
{
    internal static void Run(Action<bool, string> check, InvoiceDocument invoice, FrenchReporting15Envelope envelope)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var source = XDocument.Parse(Encoding.UTF8.GetString(InvoiceXml.Write(invoice with { ProcessId = "S8" })));
        var transaction = source.Root!.Element(rsm + "SupplyChainTradeTransaction")!;
        var agreement = transaction.Element(ram + "ApplicableHeaderTradeAgreement")!;
        var seller = agreement.Element(ram + "SellerTradeParty")!;
        var buyer = agreement.Element(ram + "BuyerTradeParty")!;
        buyer.Element(ram + "SpecifiedLegalOrganization")!.Element(ram + "ID")!.Remove();
        var detail = transaction.Element(ram + "IncludedSupplyChainTradeLineItem")!;
        detail.Element(ram + "AssociatedDocumentLineDocument")!.Element(ram + "LineID")!.Value = "2";
        var group = new XElement(detail);
        group.Element(ram + "AssociatedDocumentLineDocument")!.Element(ram + "LineID")!.Value = "1";
        foreach (var (line, subtype) in new[] { (group, "GROUP"), (detail, "DETAIL") })
        {
            var document = line.Element(ram + "AssociatedDocumentLineDocument")!;
            if (subtype == "DETAIL") document.Add(new XElement(ram + "ParentLineID", "1"));
            document.Add(new XElement(ram + "LineStatusReasonCode", subtype));
            line.Element(ram + "SpecifiedLineTradeAgreement")!.Add(new XElement(ram + "ItemSellerTradeParty", seller.Attributes(), seller.Nodes()));
            var settlement = line.Element(ram + "SpecifiedLineTradeSettlement")!;
            foreach (var (code, value) in new[] { ("AFL", "INV-1"), ("AVV", "S1") })
                settlement.Add(new XElement(ram + "AdditionalReferencedDocument", new XElement(ram + "IssuerAssignedID", value),
                    new XElement(ram + "TypeCode", "130"), new XElement(ram + "ReferenceTypeCode", code)));
        }
        var amounts = group.Element(ram + "SpecifiedLineTradeSettlement")!.Element(ram + "SpecifiedTradeSettlementLineMonetarySummation")!;
        amounts.Add(new XElement(ram + "TaxTotalAmount", new XAttribute("currencyID", "EUR"), "0"), new XElement(ram + "GrandTotalAmount", "100"));
        detail.AddBeforeSelf(group);
        var tax = transaction.Element(ram + "ApplicableHeaderTradeSettlement")!.Element(ram + "ApplicableTradeTax")!;
        tax.Element(ram + "CategoryCode")!.Value = "Z";
        tax.Elements(ram + "ExemptionReasonCode").Remove();
        tax.Element(ram + "BasisAmount")!.AddBeforeSelf(new XElement(ram + "ExemptionReason", "#INV-1#"));
        var bytes = Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
        var context = new FrenchGroupedInvoiceReporting15Context(Convert.ToHexString(SHA256.HashData(bytes)),
            new Dictionary<string, FrenchReporting15Envelope> { ["INV-1"] = envelope })
        { PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15> { ["INV-1"] = new(BuyerIdScheme: "0223") } };
        var report = FrenchGroupedInvoiceReporting15.Create(bytes, context);
        var reportXml = report.Documents.Count == 1 ? XDocument.Parse(Encoding.UTF8.GetString(report.Documents[0].Document.Xml)) : null;
        var noScheme = FrenchGroupedInvoiceReporting15.Create(bytes, context with { PartySchemesByInvoice = null });
        var unit = FrenchGroupedUnitInvoiceBuilder15.Create(bytes).Single();
        var unitBuyer = XDocument.Parse(Encoding.UTF8.GetString(unit.Xml)).Descendants(ram + "BuyerTradeParty").Single();
        var duplicate = new XDocument(source);
        var buyerVat = duplicate.Descendants(ram + "BuyerTradeParty").Single().Element(ram + "SpecifiedTaxRegistration")!;
        buyerVat.AddAfterSelf(new XElement(buyerVat));
        var duplicateBytes = Encoding.UTF8.GetBytes(duplicate.ToString(SaveOptions.DisableFormatting));
        var ambiguous = FrenchGroupedInvoiceReporting15.Create(duplicateBytes, context with { SourceSha256 = Convert.ToHexString(SHA256.HashData(duplicateBytes)) });
        var duplicateLegal = new XDocument(source);
        duplicateLegal.Descendants(ram + "BuyerTradeParty").Single().Element(ram + "SpecifiedLegalOrganization")!
            .Add(new XElement(ram + "ID", "123456789"), new XElement(ram + "ID", "987654321"));
        var duplicateLegalBytes = Encoding.UTF8.GetBytes(duplicateLegal.ToString(SaveOptions.DisableFormatting));
        var ambiguousLegal = FrenchGroupedInvoiceReporting15.Create(duplicateLegalBytes, context with { SourceSha256 = Convert.ToHexString(SHA256.HashData(duplicateLegalBytes)) });
        var mixedScheme = new XDocument(source);
        mixedScheme.Descendants(ram + "BuyerTradeParty").Single().Element(ram + "SpecifiedTaxRegistration")!
            .Add(new XElement(ram + "ID", new XAttribute("schemeID", "FC"), "OTHER"));
        var mixedSchemeBytes = Encoding.UTF8.GetBytes(mixedScheme.ToString(SaveOptions.DisableFormatting));
        var ambiguousScheme = FrenchGroupedInvoiceReporting15.Create(mixedSchemeBytes, context with { SourceSha256 = Convert.ToHexString(SHA256.HashData(mixedSchemeBytes)) });
        var foreignBuyer = new XDocument(source);
        var foreignParty = foreignBuyer.Descendants(ram + "BuyerTradeParty").Single();
        foreignParty.Elements(ram + "SpecifiedTaxRegistration").Remove();
        foreignParty.Elements(ram + "SpecifiedLegalOrganization").Remove();
        foreignParty.Element(ram + "PostalTradeAddress")!.Element(ram + "CountryID")!.Value = "US";
        var foreignBytes = Encoding.UTF8.GetBytes(foreignBuyer.ToString(SaveOptions.DisableFormatting));
        var foreign = FrenchGroupedInvoiceReporting15.Create(foreignBytes, context with
        {
            SourceSha256 = Convert.ToHexString(SHA256.HashData(foreignBytes)),
            PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15> { ["INV-1"] = new(BuyerIdScheme: "0227") }
        });
        var foreignXml = foreign.Documents.Count == 1 ? XDocument.Parse(Encoding.UTF8.GetString(foreign.Documents[0].Document.Xml)) : null;
        var foreignUnit = FrenchGroupedUnitInvoiceBuilder15.Create(foreignBytes).Single();
        var foreignUnitBuyer = XDocument.Parse(Encoding.UTF8.GetString(foreignUnit.Xml)).Descendants(ram + "BuyerTradeParty").Single();
        var numericVat = new XDocument(source);
        numericVat.Descendants(ram + "BuyerTradeParty").Single().Element(ram + "SpecifiedTaxRegistration")!.Element(ram + "ID")!.Value = "123456789";
        var numericBytes = Encoding.UTF8.GetBytes(numericVat.ToString(SaveOptions.DisableFormatting));
        var wrongLegalScheme = FrenchGroupedInvoiceReporting15.Create(numericBytes, context with
        {
            SourceSha256 = Convert.ToHexString(SHA256.HashData(numericBytes)),
            PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15> { ["INV-1"] = new(BuyerIdScheme: "0002") }
        });
        check(report.Complete && (string?)reportXml?.Descendants("Buyer").Single().Element("CompanyId") == "FR987" &&
            (string?)reportXml?.Descendants("Buyer").Single().Element("CompanyId")?.Attribute("schemeId") == "0223" &&
            unitBuyer.Element(ram + "SpecifiedLegalOrganization")?.Element(ram + "ID") is null &&
            (string?)unitBuyer.Element(ram + "SpecifiedTaxRegistration")?.Element(ram + "ID") == "FR987" &&
            !noScheme.Complete && noScheme.Documents.Count == 0 && !ambiguous.Complete && ambiguous.Documents.Count == 0 &&
            !ambiguousLegal.Complete && ambiguousLegal.Documents.Count == 0 &&
            !ambiguousScheme.Complete && ambiguousScheme.Documents.Count == 0 &&
            !wrongLegalScheme.Complete && wrongLegalScheme.Documents.Count == 0,
            "CII multi-seller reporting maps a VAT-only buyer with explicit scheme while preserving the unit party");
        check(foreign.Complete && (string?)foreignXml?.Descendants("Buyer").Single().Element("CompanyId") == "USBuyer" &&
            (string?)foreignXml?.Descendants("Buyer").Single().Element("CompanyId")?.Attribute("schemeId") == "0227" &&
            foreignUnitBuyer.Element(ram + "SpecifiedLegalOrganization")?.Element(ram + "ID") is null && !foreignUnitBuyer.Elements(ram + "SpecifiedTaxRegistration").Any(),
            "CII multi-seller reporting derives an explicitly selected outside-EU buyer identifier from source facts");
    }
}
