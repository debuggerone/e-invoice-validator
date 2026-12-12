using System.Text;
using EInvoice.SDK.France;
using EInvoice.Validation;

namespace SmokeCases.France;

internal static class FrenchMultiSellerGrossCases
{
    internal static void Run(Action<bool, string> check, LoadedRulePackage package)
    {
        foreach (var ubl in new[] { false, true })
        {
            var second = Lines(ubl, "0.03");
            var gross = ubl ? new Dictionary<string, string> { ["A"] = "10.00", ["B"] = "10.03" } : null;
            var malformedTax = ReplaceFirstTax(second, ubl, duplicate: true);
            var malformedNet = ReplaceFirstNet(second, ubl);
            var malformedProcess = DuplicateFirstProcess(second, ubl);
            var malformedReference = DuplicateFirstInvoiceReference(second, ubl);
            var malformedGross = ubl ? second : second.Replace("<a:GrandTotalAmount>10.00</a:GrandTotalAmount>", "<a:GrandTotalAmount>bad</a:GrandTotalAmount>");
            var ublGross = ubl ? new Dictionary<string, string> { ["A"] = "bad", ["B"] = "10.03" } : null;
            foreach (var (input, amounts) in new[] { (malformedTax, gross), (malformedNet, gross), (malformedProcess, gross),
                         (malformedReference, gross), (malformedGross, ubl ? ublGross : gross) })
            {
                var result = FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(input), amounts);
                check(!result.Complete && HasError(result),
                    "An ambiguous group does not hide a separate group's gross-tolerance violation");
            }
            var extraFacts = ubl ? new Dictionary<string, string> { ["A"] = "10.00", ["B"] = "10.03", ["unknown"] = "bad" } :
                new Dictionary<string, string> { ["unknown"] = "5.00" };
            var unusedFacts = FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(second), extraFacts);
            check(!unusedFacts.Complete && HasError(unusedFacts) && !unusedFacts.Issues.Any(i => i.Rule == "BR-FR-DEC-01"),
                "Unmatched UBL gross facts or inapplicable facts on CII do not hide an independently determined group error");
            var boundary = Lines(ubl, "0.02");
            var accepted = Lines(ubl, "0.01");
            var boundaryResult = FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(boundary),
                ubl ? new Dictionary<string, string> { ["A"] = "10.00", ["B"] = "10.02" } : null);
            var acceptedResult = FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(accepted),
                ubl ? new Dictionary<string, string> { ["A"] = "10.00", ["B"] = "10.01" } : null);
            check(!boundaryResult.Complete && !HasError(boundaryResult) && boundaryResult.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "information") &&
                !HasError(acceptedResult) && !acceptedResult.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "information"),
                "Nested DETAIL boundaries remain undecided only when the two supported counts disagree");
            var missingTax = ReplaceFirstTax(second, ubl, duplicate: false);
            var missingResult = FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(missingTax), gross);
            check(!missingResult.Complete && HasError(missingResult) && missingResult.Issues.Any(i => i.Rule == "BR-FR-MV-09" && i.Severity == "error"),
                "A missing group tax and a separate gross-tolerance error are both retained");
            var composite = new French15CompositeValidator(package).CheckInvoice(Encoding.UTF8.GetBytes(malformedTax), false, null, groupGrossAmounts: gross);
            check(composite.Outcome == "rejected" && composite.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error"),
                "The invoice composite retains the independent grouped gross error");
            var largeDifference = ubl ? second : second.Replace("<a:GrandTotalAmount>10.03</a:GrandTotalAmount>", "<a:GrandTotalAmount>10.06</a:GrandTotalAmount>");
            var parent = ubl ? "<cac:BillingReferenceLine><cbc:ID>A</cbc:ID></cac:BillingReferenceLine>" : "<a:ParentLineID>A</a:ParentLineID>";
            var missingParent = parent.Replace(">A<", ">MISSING<");
            var selfParent = parent.Replace(">A<", ">A1<");
            var conservativeGross = ubl ? new Dictionary<string, string> { ["A"] = "10.00", ["B"] = "10.06" } : null;
            foreach (var broken in new[] { largeDifference.Replace(parent, missingParent), largeDifference.Replace(parent, selfParent) })
            {
                var result = FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(broken), conservativeGross);
                check(!result.Complete && HasError(result),
                    "A hierarchy error cannot hide a gross difference larger than the total possible line tolerance");
            }
            var duplicatedId = ubl ? largeDifference.Replace("<cbc:ID>B2</cbc:ID>", "<cbc:ID>A1</cbc:ID>") :
                largeDifference.Replace("<a:LineID>B2</a:LineID>", "<a:LineID>A1</a:LineID>");
            check(HasError(FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(duplicatedId), conservativeGross)),
                "An unrelated duplicate line identifier does not hide a gross discrepancy beyond the global upper bound");
            var uncertainHierarchy = FrenchMultiSeller15Supplement.Check(Encoding.UTF8.GetBytes(second.Replace(parent, missingParent)), gross);
            check(!uncertainHierarchy.Complete && !HasError(uncertainHierarchy),
                "A smaller gross difference stays incomplete when the hierarchy cannot establish a safe tolerance");
        }
    }

    private static bool HasError(FrenchMultiSeller15Result result) => result.Issues.Any(i => i.Rule == "BR-FR-MV-10" && i.Severity == "error");

    private static string Lines(bool ubl, string difference)
    {
        var gross = difference == "0.01" ? "10.01" : difference == "0.02" ? "10.02" : "10.03";
        if (!ubl)
        {
            return """<r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>S8</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:ID>INV</a:ID><a:TypeCode>380</a:TypeCode></r:ExchangedDocument><r:SupplyChainTradeTransaction><a:ApplicableHeaderTradeSettlement><a:InvoiceCurrencyCode>EUR</a:InvoiceCurrencyCode></a:ApplicableHeaderTradeSettlement>""" +
                CiiLine("A", null, "GROUP", "F1", "10.00", "10.00") + CiiLine("A1", "A", "DETAIL", "F1", "10.00", null) +
                CiiLine("B", null, "GROUP", "F2", "10.00", gross) + CiiLine("B1", "B", "DETAIL", "F2", "10.00", null) +
                CiiLine("B2", "B1", "DETAIL", "F2", "10.00", null) + "</r:SupplyChainTradeTransaction></r:CrossIndustryInvoice>";
        }
        return """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>INV</cbc:ID><cbc:ProfileID>S8</cbc:ProfileID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>""" +
            UblLine("A", null, "GROUP", "F1") + UblLine("A1", "A", "DETAIL", "F1") + UblLine("B", null, "GROUP", "F2") +
            UblLine("B1", "B", "DETAIL", "F2") + UblLine("B2", "B1", "DETAIL", "F2") + "</Invoice>";
    }

    private static string CiiLine(string id, string? parent, string subtype, string invoice, string net, string? gross)
    {
        var parentField = parent is null ? "" : "<a:ParentLineID>" + parent + "</a:ParentLineID>";
        var grossFields = gross is null ? "" : "<a:TaxTotalAmount>0.00</a:TaxTotalAmount><a:GrandTotalAmount>" + gross + "</a:GrandTotalAmount>";
        return "<a:IncludedSupplyChainTradeLineItem><a:AssociatedDocumentLineDocument><a:LineID>" + id + "</a:LineID>" + parentField + "<a:LineStatusReasonCode>" + subtype + "</a:LineStatusReasonCode></a:AssociatedDocumentLineDocument>" +
            "<a:SpecifiedLineTradeAgreement><a:ItemSellerTradeParty><a:Name>Seller</a:Name><a:PostalTradeAddress><a:CountryID>FR</a:CountryID></a:PostalTradeAddress><a:SpecifiedLegalOrganization><a:ID>123456789</a:ID></a:SpecifiedLegalOrganization></a:ItemSellerTradeParty></a:SpecifiedLineTradeAgreement>" +
            "<a:SpecifiedLineTradeSettlement><a:SpecifiedTradeSettlementLineMonetarySummation><a:LineTotalAmount>" + net + "</a:LineTotalAmount>" + grossFields + "</a:SpecifiedTradeSettlementLineMonetarySummation>" +
            "<a:AdditionalReferencedDocument><a:IssuerAssignedID>" + invoice + "</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument>" +
            "<a:AdditionalReferencedDocument><a:IssuerAssignedID>B1</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AVV</a:ReferenceTypeCode></a:AdditionalReferencedDocument>" +
            "<a:ApplicableTradeTax><a:ExemptionReason>#" + invoice + "#</a:ExemptionReason></a:ApplicableTradeTax></a:SpecifiedLineTradeSettlement></a:IncludedSupplyChainTradeLineItem>";
    }

    private static string UblLine(string id, string? parent, string subtype, string invoice)
    {
        var parentField = parent is null ? "" : "<cac:BillingReferenceLine><cbc:ID>" + parent + "</cbc:ID></cac:BillingReferenceLine>";
        return "<cac:InvoiceLine><cbc:ID>" + id + "</cbc:ID><cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount>" +
            "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>INV</cbc:ID><cbc:DocumentStatusCode>" + subtype + "</cbc:DocumentStatusCode></cac:InvoiceDocumentReference>" + parentField + "</cac:BillingReference>" +
            "<cac:DocumentReference><cbc:ID schemeID=\"AFL\">" + invoice + "</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>" +
            "<cac:DocumentReference><cbc:ID schemeID=\"AVV\">B1</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>" +
            "<cac:TaxTotal><cbc:TaxAmount>0.00</cbc:TaxAmount></cac:TaxTotal><cac:Item><cac:ManufacturerParty><cac:PartyLegalEntity><cbc:CompanyID>123456789</cbc:CompanyID><cbc:RegistrationName>Seller</cbc:RegistrationName></cac:PartyLegalEntity><cac:PostalAddress><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:PostalAddress></cac:ManufacturerParty><cac:ClassifiedTaxCategory><cbc:TaxExemptionReason>#" + invoice + "#</cbc:TaxExemptionReason></cac:ClassifiedTaxCategory></cac:Item></cac:InvoiceLine>";
    }

    private static string ReplaceFirstTax(string xml, bool ubl, bool duplicate)
    {
        var field = ubl ? "<cbc:TaxAmount>0.00</cbc:TaxAmount>" : "<a:TaxTotalAmount>0.00</a:TaxTotalAmount>";
        var position = xml.IndexOf(field, StringComparison.Ordinal);
        return xml.Remove(position, field.Length).Insert(position, duplicate ? field + field : "");
    }

    private static string ReplaceFirstNet(string xml, bool ubl)
    {
        var field = ubl ? "<cbc:LineExtensionAmount>10.00</cbc:LineExtensionAmount>" : "<a:LineTotalAmount>10.00</a:LineTotalAmount>";
        var position = xml.IndexOf(field, StringComparison.Ordinal);
        return xml.Remove(position, field.Length).Insert(position, field.Replace("10.00", "bad"));
    }

    private static string DuplicateFirstProcess(string xml, bool ubl)
    {
        var field = ubl ? "<cac:DocumentReference><cbc:ID schemeID=\"AVV\">B1</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>" :
            "<a:AdditionalReferencedDocument><a:IssuerAssignedID>B1</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AVV</a:ReferenceTypeCode></a:AdditionalReferencedDocument>";
        var position = xml.IndexOf(field, StringComparison.Ordinal);
        return xml.Insert(position, field);
    }

    private static string DuplicateFirstInvoiceReference(string xml, bool ubl)
    {
        var field = ubl ? "<cac:DocumentReference><cbc:ID schemeID=\"AFL\">F1</cbc:ID><cbc:DocumentTypeCode>130</cbc:DocumentTypeCode></cac:DocumentReference>" :
            "<a:AdditionalReferencedDocument><a:IssuerAssignedID>F1</a:IssuerAssignedID><a:TypeCode>130</a:TypeCode><a:ReferenceTypeCode>AFL</a:ReferenceTypeCode></a:AdditionalReferencedDocument>";
        var position = xml.IndexOf(field, StringComparison.Ordinal);
        return xml.Insert(position, field);
    }
}
