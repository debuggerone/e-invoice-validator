using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static void CollectCiiLosses(XElement element, List<string> losses, string path, string? documentCurrency, List<InvoiceExtension>? extensions)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == Rsm + "CrossIndustryInvoice" => new() { Rsm + "ExchangedDocumentContext", Rsm + "ExchangedDocument", Rsm + "SupplyChainTradeTransaction" },
            var n when n == Rsm + "ExchangedDocumentContext" => new() { Ram + "GuidelineSpecifiedDocumentContextParameter", Ram + "BusinessProcessSpecifiedDocumentContextParameter", Ram + "TestIndicator" },
            var n when n == Ram + "GuidelineSpecifiedDocumentContextParameter" || n == Ram + "BusinessProcessSpecifiedDocumentContextParameter" => new() { Ram + "ID" },
            var n when n == Rsm + "ExchangedDocument" => new() { Ram + "ID", Ram + "TypeCode", Ram + "IssueDateTime", Ram + "CopyIndicator", Ram + "IncludedNote" },
            var n when n == Ram + "TestIndicator" || n == Ram + "CopyIndicator" => new() { Udt + "Indicator" },
            var n when n == Ram + "IssueDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "IncludedNote" && element.Parent?.Name == Rsm + "ExchangedDocument" => new() { Ram + "Content", Ram + "SubjectCode" },
            var n when n == Ram + "IncludedNote" => new() { Ram + "Content" },
            var n when n == Rsm + "SupplyChainTradeTransaction" => new() { Ram + "ApplicableHeaderTradeAgreement", Ram + "ApplicableHeaderTradeDelivery", Ram + "IncludedSupplyChainTradeLineItem", Ram + "ApplicableHeaderTradeSettlement" },
            var n when n == Ram + "ApplicableHeaderTradeDelivery" => new() { Ram + "ShipToTradeParty", Ram + "ActualDeliverySupplyChainEvent", Ram + "DespatchAdviceReferencedDocument", Ram + "ReceivingAdviceReferencedDocument" },
            var n when n == Ram + "ShipToTradeParty" => new() { Ram + "ID", Ram + "GlobalID", Ram + "Name", Ram + "PostalTradeAddress" },
            var n when n == Ram + "ActualDeliverySupplyChainEvent" => new() { Ram + "OccurrenceDateTime" },
            var n when n == Ram + "OccurrenceDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "ApplicableHeaderTradeAgreement" => new() { Ram + "SellerTradeParty", Ram + "BuyerTradeParty", Ram + "SellerTaxRepresentativeTradeParty", Ram + "BuyerReference", Ram + "SellerOrderReferencedDocument", Ram + "BuyerOrderReferencedDocument", Ram + "ContractReferencedDocument", Ram + "AdditionalReferencedDocument", Ram + "SpecifiedProcuringProject" },
            var n when n == Ram + "SpecifiedProcuringProject" => new() { Ram + "ID", Ram + "Name" },
            var n when n == Ram + "SellerTaxRepresentativeTradeParty" => new() { Ram + "Name", Ram + "PostalTradeAddress", Ram + "SpecifiedTaxRegistration" },
            var n when n == Ram + "AdditionalReferencedDocument" && n == element.Name && element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && Text(element.Element(Ram + "TypeCode")) == "916" => new() { Ram + "IssuerAssignedID", Ram + "URIID", Ram + "TypeCode", Ram + "Name", Ram + "AttachmentBinaryObject" },
            var n when n == Ram + "AdditionalReferencedDocument" && element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && Text(element.Element(Ram + "TypeCode")) == "50" => new() { Ram + "IssuerAssignedID", Ram + "TypeCode" },
            var n when n == Ram + "AdditionalReferencedDocument" && (element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" || element.Parent?.Name == Ram + "SpecifiedLineTradeSettlement") && Text(element.Element(Ram + "TypeCode")) == "130" => new() { Ram + "IssuerAssignedID", Ram + "TypeCode", Ram + "ReferenceTypeCode" },
            var n when n == Ram + "BuyerOrderReferencedDocument" || n == Ram + "SellerOrderReferencedDocument" || n == Ram + "ContractReferencedDocument" || n == Ram + "DespatchAdviceReferencedDocument" || n == Ram + "ReceivingAdviceReferencedDocument" => new() { Ram + "IssuerAssignedID" },
            var n when n == Ram + "InvoiceReferencedDocument" => new() { Ram + "IssuerAssignedID", Ram + "FormattedIssueDateTime" },
            var n when n == Ram + "FormattedIssueDateTime" => new() { Qdt + "DateTimeString" },
            var n when n == Ram + "SellerTradeParty" || n == Ram + "BuyerTradeParty" => new() { Ram + "ID", Ram + "GlobalID", Ram + "Name", Ram + "Description", Ram + "SpecifiedLegalOrganization", Ram + "DefinedTradeContact", Ram + "URIUniversalCommunication", Ram + "SpecifiedTaxRegistration", Ram + "PostalTradeAddress" },
            var n when n == Ram + "DefinedTradeContact" => new() { Ram + "PersonName", Ram + "TelephoneUniversalCommunication", Ram + "EmailURIUniversalCommunication" },
            var n when n == Ram + "TelephoneUniversalCommunication" => new() { Ram + "CompleteNumber" },
            var n when n == Ram + "EmailURIUniversalCommunication" => new() { Ram + "URIID" },
            var n when n == Ram + "SpecifiedLegalOrganization" => new() { Ram + "ID", Ram + "TradingBusinessName" },
            var n when n == Ram + "URIUniversalCommunication" => new() { Ram + "URIID" },
            var n when n == Ram + "SpecifiedTaxRegistration" => new() { Ram + "ID" },
            var n when n == Ram + "PostalTradeAddress" => new() { Ram + "PostcodeCode", Ram + "LineOne", Ram + "LineTwo", Ram + "LineThree", Ram + "CityName", Ram + "CountrySubDivisionName", Ram + "CountryID" },
            var n when n == Ram + "IncludedSupplyChainTradeLineItem" => new() { Ram + "AssociatedDocumentLineDocument", Ram + "SpecifiedTradeProduct", Ram + "SpecifiedLineTradeAgreement", Ram + "SpecifiedLineTradeDelivery", Ram + "SpecifiedLineTradeSettlement" },
            var n when n == Ram + "AssociatedDocumentLineDocument" => new() { Ram + "LineID", Ram + "IncludedNote" },
            var n when n == Ram + "SpecifiedTradeProduct" => new() { Ram + "GlobalID", Ram + "SellerAssignedID", Ram + "BuyerAssignedID", Ram + "Name", Ram + "Description", Ram + "ApplicableProductCharacteristic", Ram + "DesignatedProductClassification", Ram + "OriginTradeCountry" },
            var n when n == Ram + "ApplicableProductCharacteristic" => new() { Ram + "Description", Ram + "Value" },
            var n when n == Ram + "DesignatedProductClassification" => new() { Ram + "ClassCode" },
            var n when n == Ram + "OriginTradeCountry" => new() { Ram + "ID" },
            var n when n == Ram + "SpecifiedLineTradeAgreement" => new() { Ram + "BuyerOrderReferencedDocument", Ram + "GrossPriceProductTradePrice", Ram + "NetPriceProductTradePrice" },
            var n when n == Ram + "GrossPriceProductTradePrice" => new() { Ram + "ChargeAmount", Ram + "BasisQuantity", Ram + "AppliedTradeAllowanceCharge" },
            var n when n == Ram + "AppliedTradeAllowanceCharge" => new() { Ram + "ChargeIndicator", Ram + "ActualAmount" },
            var n when n == Ram + "NetPriceProductTradePrice" => new() { Ram + "ChargeAmount", Ram + "BasisQuantity" },
            var n when n == Ram + "SpecifiedLineTradeDelivery" => new() { Ram + "BilledQuantity" },
            var n when n == Ram + "SpecifiedLineTradeSettlement" => new() { Ram + "ApplicableTradeTax", Ram + "BillingSpecifiedPeriod", Ram + "SpecifiedTradeAllowanceCharge", Ram + "SpecifiedTradeSettlementLineMonetarySummation", Ram + "AdditionalReferencedDocument", Ram + "ReceivableSpecifiedTradeAccountingAccount" },
            var n when n == Ram + "SpecifiedTradeSettlementLineMonetarySummation" => new() { Ram + "LineTotalAmount" },
            var n when n == Ram + "ApplicableHeaderTradeSettlement" => new() { Ram + "CreditorReferenceID", Ram + "PaymentReference", Ram + "TaxCurrencyCode", Ram + "InvoiceCurrencyCode", Ram + "PayeeTradeParty", Ram + "SpecifiedTradeSettlementPaymentMeans", Ram + "ApplicableTradeTax", Ram + "BillingSpecifiedPeriod", Ram + "SpecifiedTradeAllowanceCharge", Ram + "SpecifiedTradePaymentTerms", Ram + "SpecifiedTradeSettlementHeaderMonetarySummation", Ram + "InvoiceReferencedDocument", Ram + "ReceivableSpecifiedTradeAccountingAccount" },
            var n when n == Ram + "PayeeTradeParty" => new() { Ram + "ID", Ram + "GlobalID", Ram + "Name", Ram + "SpecifiedLegalOrganization" },
            var n when n == Ram + "ReceivableSpecifiedTradeAccountingAccount" => new() { Ram + "ID" },
            var n when n == Ram + "ApplicableTradeTax" => new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent", Ram + "BasisAmount", Ram + "CalculatedAmount", Ram + "ExemptionReasonCode", Ram + "ExemptionReason", Ram + "TaxPointDate", Ram + "DueDateTypeCode" },
            var n when n == Ram + "TaxPointDate" => new() { Udt + "DateString" },
            var n when n == Ram + "SpecifiedTradeAllowanceCharge" => new() { Ram + "ChargeIndicator", Ram + "CalculationPercent", Ram + "BasisAmount", Ram + "ActualAmount", Ram + "ReasonCode", Ram + "Reason", Ram + "CategoryTradeTax" },
            var n when n == Ram + "ChargeIndicator" => new() { Udt + "Indicator" },
            var n when n == Ram + "CategoryTradeTax" => new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent" },
            var n when n == Ram + "SpecifiedTradeSettlementPaymentMeans" => new() { Ram + "TypeCode", Ram + "Information", Ram + "ApplicableTradeSettlementFinancialCard", Ram + "PayerPartyDebtorFinancialAccount", Ram + "PayeePartyCreditorFinancialAccount", Ram + "PayeeSpecifiedCreditorFinancialInstitution" },
            var n when n == Ram + "ApplicableTradeSettlementFinancialCard" => new() { Ram + "ID", Ram + "CardholderName" },
            var n when n == Ram + "PayerPartyDebtorFinancialAccount" => new() { Ram + "IBANID", Ram + "ProprietaryID" },
            var n when n == Ram + "PayeePartyCreditorFinancialAccount" => new() { Ram + "IBANID", Ram + "AccountName", Ram + "ProprietaryID" },
            var n when n == Ram + "PayeeSpecifiedCreditorFinancialInstitution" => new() { Ram + "BICID" },
            var n when n == Ram + "BillingSpecifiedPeriod" => new() { Ram + "StartDateTime", Ram + "EndDateTime" },
            var n when n == Ram + "StartDateTime" || n == Ram + "EndDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "SpecifiedTradePaymentTerms" => new() { Ram + "Description", Ram + "DueDateDateTime", Ram + "DirectDebitMandateID" },
            var n when n == Ram + "DueDateDateTime" => new() { Udt + "DateTimeString" },
            var n when n == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation" => new() { Ram + "LineTotalAmount", Ram + "ChargeTotalAmount", Ram + "AllowanceTotalAmount", Ram + "TaxBasisTotalAmount", Ram + "TaxTotalAmount", Ram + "RoundingAmount", Ram + "GrandTotalAmount", Ram + "TotalPrepaidAmount", Ram + "DuePayableAmount" },
            _ => new()
        };
        if (element.Name == Ram + "BuyerOrderReferencedDocument" && element.Parent?.Name == Ram + "SpecifiedLineTradeAgreement")
            supported = new() { Ram + "LineID" };
        if (element.Name == Ram + "AppliedTradeAllowanceCharge" && Bool(element.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator")) != false)
            losses.Add(path + "/ChargeIndicator/Indicator (price-level charge or missing indicator is not modeled as a discount)");
        if (element.Name == Ram + "SpecifiedLegalOrganization" && element.Parent?.Name == Ram + "PayeeTradeParty")
            supported = new() { Ram + "ID" };
        if (element.Name == Ram + "AdditionalReferencedDocument" && element.Parent?.Name == Ram + "ApplicableHeaderTradeAgreement" && Text(element.Element(Ram + "TypeCode")) is not ("916" or "50" or "130"))
            losses.Add(path + "/TypeCode (non-BG-24 document reference is not modeled)");
        if (element.Name == Ram + "AdditionalReferencedDocument" && element.Parent?.Name == Ram + "SpecifiedLineTradeSettlement" && Text(element.Element(Ram + "TypeCode")) != "130")
            losses.Add(path + "/TypeCode (line document reference is not an invoiced object)");
        if (element.Name == Ram + "ApplicableHeaderTradeAgreement" && extensions is null)
            foreach (var code in new[] { "50", "130" })
                foreach (var extra in element.Elements(Ram + "AdditionalReferencedDocument").Where(x => Text(x.Element(Ram + "TypeCode")) == code).Skip(1))
                    CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        if (element.Name == Ram + "SpecifiedLineTradeSettlement" && extensions is null)
            foreach (var extra in element.Elements(Ram + "AdditionalReferencedDocument").Where(x => Text(x.Element(Ram + "TypeCode")) == "130").Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        if (element.Name == Ram + "DueDateTypeCode" && element.Parent?.Name == Ram + "ApplicableTradeTax" && Text(element) is not ("5" or "29" or "72"))
            losses.Add(path + " (unsupported tax point date code)");
        if (element.Name == Ram + "ApplicableTradeTax" && path.Contains("/SpecifiedLineTradeSettlement/", StringComparison.Ordinal))
            supported = new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent" };
        if (element.Name == Ram + "GlobalID" && (element.Parent?.Name == Ram + "SellerTradeParty" || element.Parent?.Name == Ram + "BuyerTradeParty") && element.Attribute("schemeID") is null)
            losses.Add(path + " (global party identifier has no scheme)");
        if (extensions is null && (element.Name == Ram + "PayeeTradeParty" || element.Name == Ram + "ShipToTradeParty") && element.Element(Ram + "ID") is not null && element.Element(Ram + "GlobalID") is not null)
            losses.Add(path + "/ID (both local and global identifiers cannot be represented together)");
        if (element.Name == Ram + "GlobalID" && (element.Parent?.Name == Ram + "PayeeTradeParty" || element.Parent?.Name == Ram + "ShipToTradeParty") && element.Attribute("schemeID") is null)
            losses.Add(path + "/@schemeID (global identifier has no scheme)");
        if (extensions is null && element.Name == Ram + "SpecifiedTaxRegistration" && element.Element(Ram + "ID") is { } taxId && (string?)taxId.Attribute("schemeID") is not ("VA" or "FC"))
            losses.Add(path + "/ID (tax registration is not identified as VAT)");
        if (extensions is null && element.Name == Ram + "SpecifiedTaxRegistration" && element.Parent?.Name == Ram + "SellerTaxRepresentativeTradeParty" && (string?)element.Element(Ram + "ID")?.Attribute("schemeID") != "VA")
            losses.Add(path + "/ID/@schemeID (representative registration is not identified as VAT)");
        if (extensions is null && (element.Name == Ram + "SellerTradeParty" || element.Name == Ram + "BuyerTradeParty") && element.Elements(Ram + "SpecifiedTaxRegistration").GroupBy(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID")).Any(x => (x.Key is "VA" or "FC") && x.Count() > 1))
            losses.Add(path + "/SpecifiedTaxRegistration (duplicate VAT or tax registration)");
        if (extensions is null && element.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation")
        {
            var groups = element.Elements(Ram + "TaxTotalAmount").GroupBy(x => (string?)x.Attribute("currencyID") ?? documentCurrency);
            foreach (var group in groups.Where(x => x.Count() > 1))
                losses.Add(path + "/TaxTotalAmount (multiple totals in one currency)");
        }
        if (extensions is null && (element.Name == Ram + "PayeePartyCreditorFinancialAccount" || element.Name == Ram + "PayerPartyDebtorFinancialAccount") &&
            element.Element(Ram + "IBANID") is not null && element.Element(Ram + "ProprietaryID") is not null)
            losses.Add(path + "/ProprietaryID (both IBAN and proprietary identifiers cannot be represented together)");
        var repeatable = element.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation"
            ? new[] { Ram + "TaxTotalAmount" }
            : element.Name == Rsm + "ExchangedDocument" || extensions is not null && element.Name == Ram + "AssociatedDocumentLineDocument"
            ? new[] { Ram + "IncludedNote" }
            : element.Name == Ram + "ApplicableHeaderTradeAgreement"
            ? new[] { Ram + "AdditionalReferencedDocument" }
            : element.Name == Ram + "ApplicableHeaderTradeSettlement"
            ? new[] { Ram + "ApplicableTradeTax", Ram + "SpecifiedTradeAllowanceCharge", Ram + "InvoiceReferencedDocument", Ram + "SpecifiedTradeSettlementPaymentMeans" }
            : element.Name == Ram + "SpecifiedLineTradeSettlement"
                ? new[] { Ram + "SpecifiedTradeAllowanceCharge", Ram + "AdditionalReferencedDocument" }
                : element.Name == Ram + "SpecifiedTradeProduct"
                    ? new[] { Ram + "DesignatedProductClassification", Ram + "ApplicableProductCharacteristic" }
            : extensions is not null && element.Name == Ram + "SellerTaxRepresentativeTradeParty"
                    ? new[] { Ram + "SpecifiedTaxRegistration" }
            : element.Name == Ram + "SellerTradeParty" || element.Name == Ram + "BuyerTradeParty"
                        ? new[] { Ram + "SpecifiedTaxRegistration", Ram + "ID", Ram + "GlobalID" }
                    : new[] { Ram + "IncludedSupplyChainTradeLineItem" };
        RecordTrimmedTextLoss(element, losses, path);
        var capturedDuplicates = RecordRepeatedSingletons(element, losses, path, repeatable, extensions);
        foreach (var (child, index, count) in element.Elements().GroupBy(x => x.Name).SelectMany(group => group.Select((child, index) => (child, index, count: group.Count()))))
        {
            if (capturedDuplicates.Contains(child))
                continue;
            var childPath = path + "/" + LossPathName(child.Name) + (count > 1 ? "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
            if (extensions is not null && child.Name == Ram + "ID" &&
                (element.Name == Ram + "PayeeTradeParty" || element.Name == Ram + "ShipToTradeParty") && element.Element(Ram + "GlobalID") is not null)
            {
                CaptureCiiExtension(extensions, child, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "SpecifiedTaxRegistration" &&
                (element.Name == Ram + "SellerTradeParty" || element.Name == Ram + "BuyerTradeParty" || element.Name == Ram + "SellerTaxRepresentativeTradeParty"))
            {
                var scheme = (string?)child.Element(Ram + "ID")?.Attribute("schemeID");
                var modeledScheme = element.Name == Ram + "SellerTaxRepresentativeTradeParty" ? scheme == "VA" : scheme is "VA" or "FC";
                if (!modeledScheme || element.Elements(child.Name).First(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == scheme) != child)
                {
                    CaptureCiiExtension(extensions, child, childPath);
                    continue;
                }
            }
            if (extensions is not null && child.Name == Ram + "ProprietaryID" &&
                (element.Name == Ram + "PayeePartyCreditorFinancialAccount" || element.Name == Ram + "PayerPartyDebtorFinancialAccount") && element.Element(Ram + "IBANID") is not null)
            {
                CaptureCiiExtension(extensions, child, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "TaxTotalAmount" && element.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation")
            {
                var currency = (string?)child.Attribute("currencyID") ?? documentCurrency;
                var taxCurrency = Text(element.Parent?.Element(Ram + "TaxCurrencyCode"));
                if (currency != documentCurrency && currency != taxCurrency || element.Elements(child.Name).First(x => ((string?)x.Attribute("currencyID") ?? documentCurrency) == currency) != child)
                {
                    CaptureCiiExtension(extensions, child, childPath);
                    continue;
                }
            }
            if (extensions is null && child.Name == Ram + "IncludedNote" && child.Element(Ram + "Content") is null)
            {
                CollectUnsupportedSubtree(child, losses, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "IncludedNote" &&
                (element.Name == Rsm + "ExchangedDocument" && child.Element(Ram + "Content") is null ||
                 element.Name == Ram + "AssociatedDocumentLineDocument" && child != element.Elements(Ram + "IncludedNote").FirstOrDefault(x => x.Element(Ram + "Content") is not null)))
            {
                CaptureCiiExtension(extensions, child, childPath);
                continue;
            }
            if (extensions is not null && child.Name == Ram + "AdditionalReferencedDocument" && (element.Name == Ram + "ApplicableHeaderTradeAgreement" || element.Name == Ram + "SpecifiedLineTradeSettlement"))
            {
                var code = Text(child.Element(Ram + "TypeCode"));
                var supportedCode = element.Name == Ram + "ApplicableHeaderTradeAgreement" ? code is "916" or "50" or "130" : code == "130";
                var duplicateSingleton = (code is "50" or "130") && element.Elements(child.Name).Where(x => Text(x.Element(Ram + "TypeCode")) == code).FirstOrDefault() != child;
                if (!supportedCode || duplicateSingleton)
                {
                    CaptureCiiExtension(extensions, child, childPath);
                    continue;
                }
            }
            if (!supported.Contains(child.Name))
            {
                if (extensions is null)
                    CollectUnsupportedSubtree(child, losses, childPath);
                else
                    CaptureCiiExtension(extensions, child, childPath);
            }
            else
                CollectCiiLosses(child, losses, childPath, documentCurrency, extensions);
        }
        if (element.Name == Ram + "TaxTotalAmount" && element.Parent?.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation" && element.Attribute("currencyID") is null)
            losses.Add(path + "/@currencyID (missing tax total currency)");
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.NamespaceName.Length == 0 && (attribute.Name.LocalName switch
            {
                "currencyID" => element.Name == Ram + "TaxTotalAmount" && element.Parent?.Name == Ram + "SpecifiedTradeSettlementHeaderMonetarySummation" &&
                    (string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal) || string.Equals(attribute.Value, Text(element.Parent?.Parent?.Element(Ram + "TaxCurrencyCode")), StringComparison.Ordinal)),
                "listID" or "listVersionID" => element.Name == Ram + "ClassCode" && element.Parent?.Name == Ram + "DesignatedProductClassification",
                "mimeCode" or "filename" => element.Name == Ram + "AttachmentBinaryObject" && element.Parent?.Name == Ram + "AdditionalReferencedDocument" && Text(element.Parent?.Element(Ram + "TypeCode")) == "916",
                "unitCode" => element.Name == Ram + "BilledQuantity" || (element.Name == Ram + "BasisQuantity" && (element.Parent?.Name == Ram + "NetPriceProductTradePrice" || element.Parent?.Name == Ram + "GrossPriceProductTradePrice")),
                "schemeID" => (element.Name == Ram + "GlobalID" && (element.Parent?.Name == Ram + "SpecifiedTradeProduct" || element.Parent?.Name == Ram + "SellerTradeParty" || element.Parent?.Name == Ram + "BuyerTradeParty" || element.Parent?.Name == Ram + "PayeeTradeParty" || element.Parent?.Name == Ram + "ShipToTradeParty")) || (element.Name == Ram + "URIID" && element.Parent?.Name == Ram + "URIUniversalCommunication") || (element.Name == Ram + "ID" && element.Parent?.Name == Ram + "SpecifiedLegalOrganization") || (element.Name == Ram + "ID" && element.Parent?.Name == Ram + "SpecifiedTaxRegistration" && (attribute.Value is "VA" or "FC")),
                "format" => (element.Name == Udt + "DateTimeString" || element.Name == Qdt + "DateTimeString" || element.Name == Udt + "DateString" && element.Parent?.Name == Ram + "TaxPointDate") && attribute.Value == "102",
                _ => false
            });
            if (!modeled)
            {
                var attributePath = path + "/@" + LossPathName(attribute.Name);
                if (extensions is null)
                    losses.Add(attributePath);
                else
                {
                    if (extensions.Count >= 10_000)
                        throw new FormatException("CII extension count exceeds the limit.");
                    extensions.Add(new InvoiceExtension(attributePath, path, -1, null, new InvoiceExtensionAttribute(attribute.Name.NamespaceName, attribute.Name.LocalName, attribute.Value)) { ParentSignature = CiiAnchorSignature(element) });
                }
            }
        }
    }

}
