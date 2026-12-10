using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static void CollectUblLosses(XElement element, InvoiceSyntax syntax, List<string> losses, string path, string? documentCurrency)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == (syntax == InvoiceSyntax.UblInvoice ? InvoiceNs + "Invoice" : CreditNoteNs + "CreditNote") => new()
            {
                Cbc+"CustomizationID", Cbc+"ProfileID", Cbc+"ID", Cbc+"CopyIndicator", Cbc+"IssueDate", Cbc+"DueDate", Cbc+"TaxPointDate",
                Cbc+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), Cbc+"DocumentCurrencyCode", Cbc+"TaxCurrencyCode",
                Cbc+"BuyerReference", Cbc+"AccountingCost", Cbc+"Note", Cac+"InvoicePeriod", Cac+"OrderReference", Cac+"BillingReference", Cac+"DespatchDocumentReference", Cac+"ReceiptDocumentReference", Cac+"OriginatorDocumentReference", Cac+"ContractDocumentReference", Cac+"ProjectReference", Cac+"AdditionalDocumentReference", Cac+"AccountingSupplierParty", Cac+"AccountingCustomerParty", Cac+"PayeeParty", Cac+"TaxRepresentativeParty", Cac+"Delivery", Cac+"PaymentMeans", Cac+"PaymentTerms", Cac+"AllowanceCharge",
                Cac+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine"), Cac+"TaxTotal", Cac+"LegalMonetaryTotal"
            },
            var n when n == Cac + "InvoicePeriod" && (element.Parent?.Name == InvoiceNs + "Invoice" || element.Parent?.Name == CreditNoteNs + "CreditNote") => new() { Cbc + "StartDate", Cbc + "EndDate", Cbc + "DescriptionCode" },
            var n when n == Cac + "InvoicePeriod" => new() { Cbc + "StartDate", Cbc + "EndDate" },
            var n when n == Cac + "ContractDocumentReference" || n == Cac + "DespatchDocumentReference" || n == Cac + "ReceiptDocumentReference" || n == Cac + "OriginatorDocumentReference" => new() { Cbc + "ID" },
            var n when n == Cac + "OrderReference" => new() { Cbc + "ID", Cbc + "SalesOrderID" },
            var n when n == Cac + "BillingReference" => new() { Cac + "InvoiceDocumentReference" },
            var n when n == Cac + "InvoiceDocumentReference" => new() { Cbc + "ID", Cbc + "IssueDate" },
            var n when n == Cac + "ProjectReference" => new() { Cbc + "ID" },
            var n when n == Cac + "AdditionalDocumentReference" && (Text(element.Element(Cbc + "DocumentTypeCode")) is "50" or "130") => new() { Cbc + "ID", Cbc + "DocumentTypeCode" },
            var n when n == Cac + "AdditionalDocumentReference" => new() { Cbc + "ID", Cbc + "DocumentDescription", Cac + "Attachment" },
            var n when n == Cac + "Attachment" => new() { Cbc + "EmbeddedDocumentBinaryObject", Cac + "ExternalReference" },
            var n when n == Cac + "ExternalReference" => new() { Cbc + "URI" },
            var n when n == Cac + "AccountingSupplierParty" || n == Cac + "AccountingCustomerParty" => new() { Cac + "Party" },
            var n when n == Cac + "Party" => new() { Cbc + "EndpointID", Cac + "PartyIdentification", Cac + "PartyLegalEntity", Cac + "PartyName", Cac + "PartyTaxScheme", Cac + "PostalAddress", Cac + "Contact" },
            var n when n == Cac + "PayeeParty" => new() { Cac + "PartyIdentification", Cac + "PartyName", Cac + "PartyLegalEntity" },
            var n when n == Cac + "TaxRepresentativeParty" => new() { Cac + "PartyName", Cac + "PostalAddress", Cac + "PartyTaxScheme" },
            var n when n == Cac + "PartyIdentification" => new() { Cbc + "ID" },
            var n when n == Cac + "OrderLineReference" => new() { Cbc + "LineID" },
            var n when n == Cac + "Contact" => new() { Cbc + "Name", Cbc + "Telephone", Cbc + "ElectronicMail" },
            var n when n == Cac + "PartyLegalEntity" => new() { Cbc + "RegistrationName", Cbc + "CompanyID", Cbc + "CompanyLegalForm" },
            var n when n == Cac + "PartyName" => new() { Cbc + "Name" },
            var n when n == Cac + "PartyTaxScheme" => new() { Cbc + "CompanyID", Cac + "TaxScheme" },
            var n when n == Cac + "Delivery" => new() { Cbc + "ActualDeliveryDate", Cac + "DeliveryLocation", Cac + "DeliveryParty" },
            var n when n == Cac + "DeliveryLocation" => new() { Cbc + "ID", Cac + "Address" },
            var n when n == Cac + "DeliveryParty" => new() { Cac + "PartyName" },
            var n when n == Cac + "Address" && element.Parent?.Name == Cac + "DeliveryLocation" => new() { Cbc + "StreetName", Cbc + "AdditionalStreetName", Cbc + "CityName", Cbc + "PostalZone", Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country" },
            var n when n == Cac + "AllowanceCharge" => new() { Cbc + "ChargeIndicator", Cbc + "AllowanceChargeReasonCode", Cbc + "AllowanceChargeReason", Cbc + "MultiplierFactorNumeric", Cbc + "Amount", Cbc + "BaseAmount", Cac + "TaxCategory" },
            var n when n == Cac + "PaymentTerms" => new() { Cbc + "Note" },
            var n when n == Cac + "PaymentMeans" => new() { Cbc + "PaymentMeansCode", Cbc + "PaymentDueDate", Cbc + "InstructionNote", Cbc + "PaymentID", Cac + "PayeeFinancialAccount", Cac + "CardAccount", Cac + "PaymentMandate" },
            var n when n == Cac + "CardAccount" => new() { Cbc + "PrimaryAccountNumberID", Cbc + "NetworkID", Cbc + "HolderName" },
            var n when n == Cac + "PaymentMandate" => new() { Cbc + "ID", Cac + "PayerFinancialAccount" },
            var n when n == Cac + "PayerFinancialAccount" => new() { Cbc + "ID" },
            var n when n == Cac + "PayeeFinancialAccount" => new() { Cbc + "ID", Cbc + "Name", Cac + "FinancialInstitutionBranch" },
            var n when n == Cac + "FinancialInstitutionBranch" => new() { Cbc + "ID" },
            var n when n == Cac + "PostalAddress" => new() { Cbc + "StreetName", Cbc + "AdditionalStreetName", Cbc + "CityName", Cbc + "PostalZone", Cbc + "CountrySubentity", Cac + "AddressLine", Cac + "Country" },
            var n when n == Cac + "AddressLine" => new() { Cbc + "Line" },
            var n when n == Cac + "Country" => new() { Cbc + "IdentificationCode" },
            var n when n == Cac + "InvoiceLine" || n == Cac + "CreditNoteLine" => new()
            {
                Cbc+"ID", Cbc+"Note", Cbc+"InvoicedQuantity", Cbc+"CreditedQuantity", Cbc+"LineExtensionAmount", Cbc+"AccountingCost", Cac+"InvoicePeriod", Cac+"OrderLineReference", Cac+"DocumentReference", Cac+"AllowanceCharge", Cac+"Item", Cac+"Price"
            },
            var n when n == Cac + "DocumentReference" && Text(element.Element(Cbc + "DocumentTypeCode")) == "130" => new() { Cbc + "ID", Cbc + "DocumentTypeCode" },
            var n when n == Cac + "Item" => new() { Cbc + "Description", Cbc + "Name", Cac + "BuyersItemIdentification", Cac + "SellersItemIdentification", Cac + "StandardItemIdentification", Cac + "OriginCountry", Cac + "CommodityClassification", Cac + "ClassifiedTaxCategory", Cac + "AdditionalItemProperty" },
            var n when n == Cac + "AdditionalItemProperty" => new() { Cbc + "Name", Cbc + "Value" },
            var n when n == Cac + "CommodityClassification" => new() { Cbc + "ItemClassificationCode" },
            var n when n == Cac + "OriginCountry" => new() { Cbc + "IdentificationCode" },
            var n when n == Cac + "BuyersItemIdentification" || n == Cac + "SellersItemIdentification" || n == Cac + "StandardItemIdentification" => new() { Cbc + "ID" },
            var n when n == Cac + "ClassifiedTaxCategory" => new() { Cbc + "ID", Cbc + "Percent", Cac + "TaxScheme" },
            var n when n == Cac + "TaxScheme" => new() { Cbc + "ID" },
            var n when n == Cac + "Price" => new() { Cbc + "PriceAmount", Cbc + "BaseQuantity", Cac + "AllowanceCharge" },
            var n when n == Cac + "TaxTotal" => new() { Cbc + "TaxAmount", Cac + "TaxSubtotal" },
            var n when n == Cac + "TaxSubtotal" => new() { Cbc + "TaxableAmount", Cbc + "TaxAmount", Cac + "TaxCategory" },
            var n when n == Cac + "TaxCategory" => new() { Cbc + "ID", Cbc + "Percent", Cbc + "TaxExemptionReasonCode", Cbc + "TaxExemptionReason", Cac + "TaxScheme" },
            var n when n == Cac + "LegalMonetaryTotal" => new()
            {
                Cbc+"LineExtensionAmount", Cbc+"TaxExclusiveAmount", Cbc+"TaxInclusiveAmount", Cbc+"AllowanceTotalAmount",
                Cbc+"ChargeTotalAmount", Cbc+"PrepaidAmount", Cbc+"PayableRoundingAmount", Cbc+"PayableAmount"
            },
            _ => new()
        };
        if (element.Name == CreditNoteNs + "CreditNote")
            supported.Remove(Cbc + "DueDate");
        if (element.Name == Cac + "InvoiceLine")
            supported.Remove(Cbc + "CreditedQuantity");
        if (element.Name == Cac + "CreditNoteLine")
            supported.Remove(Cbc + "InvoicedQuantity");
        if (element.Name == Cbc + "ID" && element.Parent?.Name == Cac + "PartyIdentification" && (string?)element.Attribute("schemeID") == "SEPA" &&
            element.Parent?.Parent?.Name != Cac + "PayeeParty" && element.Parent?.Parent?.Parent?.Name != Cac + "AccountingSupplierParty")
            losses.Add(path + " (SEPA creditor identifier outside seller or payee)");
        if (element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote")
        {
            var creditorIds = element.Descendants(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID"))
                .Where(x => (string?)x?.Attribute("schemeID") == "SEPA" && (x?.Parent?.Parent?.Name == Cac + "PayeeParty" || x?.Parent?.Parent?.Parent?.Name == Cac + "AccountingSupplierParty"));
            foreach (var extra in creditorIds.Skip(1))
                losses.Add(SourcePath(extra!) + " (additional SEPA creditor identifier)");
        }
        if (element.Name == Cac + "PayeeParty")
        {
            var identifiers = element.Elements(Cac + "PartyIdentification").ToArray();
            var nonSepa = identifiers.Select((value, index) => (value, index)).Where(x => (string?)x.value.Element(Cbc + "ID")?.Attribute("schemeID") != "SEPA").ToArray();
            foreach (var extra in nonSepa.Skip(1))
                losses.Add(path + "/PartyIdentification[" + (extra.index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]/ID (additional payee identifier)");
        }
        if (element.Name == Cac + "AdditionalDocumentReference" && element.Element(Cbc + "DocumentTypeCode") is not null && Text(element.Element(Cbc + "DocumentTypeCode")) is not ("50" or "130"))
            losses.Add(path + "/DocumentTypeCode (non-BG-24 document reference is not modeled)");
        if (element.Name == Cac + "DocumentReference" && Text(element.Element(Cbc + "DocumentTypeCode")) != "130")
            losses.Add(path + "/DocumentTypeCode (line document reference is not an invoiced object)");
        if (element.Name == Cbc + "DescriptionCode" && element.Parent?.Name == Cac + "InvoicePeriod" && Text(element) is not ("3" or "35" or "432"))
            losses.Add(path + " (unsupported tax point date code)");
        if (element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote")
        {
            var projectReferences = element.Elements(Cac + "ProjectReference").Concat(element.Elements(Cac + "AdditionalDocumentReference").Where(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "50"));
            foreach (var extra in projectReferences.Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
            foreach (var extra in element.Elements(Cac + "AdditionalDocumentReference").Where(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130").Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        }
        if ((element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote") && element.Elements(Cac + "PaymentMeans").Count(x => x.Element(Cbc + "PaymentDueDate") is not null) > 1)
            losses.Add(path + "/PaymentMeans/PaymentDueDate (multiple payment due dates cannot be represented)");
        if (element.Name == Cbc + "PaymentDueDate" && syntax == InvoiceSyntax.UblInvoice)
            losses.Add(path + " (invoice payment-level due date is not modeled as the document due date)");
        if (element.Name == Cac + "CardAccount" && Text(element.Element(Cbc + "NetworkID")) is { } network &&
            (Text(element.Element(Cbc + "PrimaryAccountNumberID")) is not { Length: > 0 } number || network != number[..1]))
            losses.Add(path + "/NetworkID (network identifier differs from the card number's first digit)");
        if (element.Name == Cac + "TaxCategory" && element.Parent?.Name == Cac + "AllowanceCharge")
            supported = new() { Cbc + "ID", Cbc + "Percent", Cac + "TaxScheme" };
        if (element.Name == Cac + "AllowanceCharge" && element.Parent?.Name == Cac + "Price")
        {
            supported = new() { Cbc + "ChargeIndicator", Cbc + "Amount", Cbc + "BaseAmount" };
            if (Bool(element.Element(Cbc + "ChargeIndicator")) != false)
                losses.Add(path + "/ChargeIndicator (price-level charge or missing indicator is not modeled as a discount)");
        }
        if (element.Name == Cac + "PartyLegalEntity" && element.Parent?.Name == Cac + "PayeeParty")
            supported = new() { Cbc + "CompanyID" };
        if (element.Name == Cac + "PartyTaxScheme" && element.Element(Cbc + "CompanyID") is not null && Text(element.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is null)
            losses.Add(path + "/TaxScheme/ID (tax registration scheme is missing)");
        if (element.Name == Cac + "PartyTaxScheme" && element.Element(Cbc + "CompanyID") is null && element.Element(Cac + "TaxScheme")?.Element(Cbc + "ID") is { } taxSchemeId)
            losses.Add(SourcePath(taxSchemeId) + " (tax scheme has no registration identifier)");
        if (element.Name == Cac + "PartyTaxScheme" && element.Parent?.Name == Cac + "TaxRepresentativeParty" && Text(element.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) != "VAT")
            losses.Add(path + "/TaxScheme/ID (representative registration is not identified as VAT)");
        if (element.Name == Cac + "Party" && element.Elements(Cac + "PartyTaxScheme").GroupBy(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID"))).Any(x => (x.Key is "VAT" or "FC") && x.Count() > 1))
            losses.Add(path + "/PartyTaxScheme (duplicate VAT or tax registration)");
        if (element.Name == Cac + "Party")
            foreach (var extra in element.Elements(Cac + "PartyTaxScheme").Where(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is { } code && code != "VAT").Skip(1))
                CollectUnsupportedSubtree(extra, losses, SourcePath(extra));
        if (element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote")
        {
            var totalsByCurrency = element.Elements(Cac + "TaxTotal").GroupBy(x => (string?)x.Element(Cbc + "TaxAmount")?.Attribute("currencyID") ?? documentCurrency);
            foreach (var group in totalsByCurrency.Where(x => x.Count() > 1))
                losses.Add(path + "/TaxTotal (multiple totals in one currency)");
            var accountingCurrency = Text(element.Element(Cbc + "TaxCurrencyCode"));
            if (accountingCurrency is not null && accountingCurrency != documentCurrency)
                foreach (var accountingTotal in element.Elements(Cac + "TaxTotal").Where(x => IsAmountCurrency(x.Element(Cbc + "TaxAmount"), accountingCurrency, false)))
                    if (accountingTotal.Elements(Cac + "TaxSubtotal").Any())
                        losses.Add(path + "/TaxTotal/TaxSubtotal (tax accounting currency subtotals are not modeled)");
        }
        RecordTrimmedTextLoss(element, losses, path);
        RecordRepeatedSingletons(element, losses, path, element.Name == Cac + "Party"
            ? new[] { Cac + "PartyIdentification", Cac + "PartyTaxScheme" }
            : element.Name == Cac + "PayeeParty"
                ? new[] { Cac + "PartyIdentification" }
            : element.Name == Cac + "Price"
                ? Array.Empty<XName>()
            : element.Name == Cac + "Item"
                ? new[] { Cac + "CommodityClassification", Cac + "AdditionalItemProperty" }
                : element.Name == InvoiceNs + "Invoice" || element.Name == CreditNoteNs + "CreditNote"
                    ? new[] { Cac + "InvoiceLine", Cac + "CreditNoteLine", Cac + "AllowanceCharge", Cac + "TaxTotal", Cac + "BillingReference", Cac + "AdditionalDocumentReference", Cac + "PaymentMeans", Cbc + "Note" }
                    : new[] { Cac + "TaxSubtotal", Cac + "AllowanceCharge" });
        foreach (var (child, index, count) in element.Elements().GroupBy(x => x.Name).SelectMany(group => group.Select((child, index) => (child, index, count: group.Count()))))
        {
            var childPath = path + "/" + LossPathName(child.Name) + (count > 1 ? "[" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
            if (!supported.Contains(child.Name))
                CollectUnsupportedSubtree(child, losses, childPath);
            else
                CollectUblLosses(child, syntax, losses, childPath, documentCurrency);
        }
        if (element.Name.Namespace == Cbc && (element.Name.LocalName is "Amount" or "BaseAmount" or "PriceAmount" or "LineExtensionAmount" or "TaxableAmount" or "TaxAmount" or "TaxExclusiveAmount" or "TaxInclusiveAmount" or "AllowanceTotalAmount" or "ChargeTotalAmount" or "PrepaidAmount" or "PayableRoundingAmount" or "PayableAmount"))
        {
            if (element.Attribute("currencyID") is null)
                losses.Add(path + "/@currencyID (missing amount currency)");
        }
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.NamespaceName.Length == 0 && (attribute.Name.LocalName switch
            {
                "currencyID" => IsUblAmountElement(element.Name) && (string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal) ||
                    (element.Name == Cbc + "TaxAmount" && element.Parent?.Name == Cac + "TaxTotal" &&
                     string.Equals(attribute.Value, Text(element.Parent?.Parent?.Element(Cbc + "TaxCurrencyCode")), StringComparison.Ordinal))),
                "listID" or "listVersionID" => element.Name == Cbc + "ItemClassificationCode",
                "mimeCode" or "filename" => element.Name == Cbc + "EmbeddedDocumentBinaryObject",
                "schemeID" => element.Name == Cbc + "EndpointID" || (element.Name == Cbc + "CompanyID" && (element.Parent?.Name == Cac + "PartyLegalEntity" || element.Parent?.Name == Cac + "PartyTaxScheme" && attribute.Value == "VA")) || (element.Name == Cbc + "ID" && (element.Parent?.Name == Cac + "StandardItemIdentification" || element.Parent?.Name == Cac + "PartyIdentification" || element.Parent?.Name == Cac + "DeliveryLocation" || (element.Parent?.Name == Cac + "AdditionalDocumentReference" || element.Parent?.Name == Cac + "DocumentReference") && Text(element.Parent?.Element(Cbc + "DocumentTypeCode")) == "130")),
                "unitCode" => element.Name == Cbc + "InvoicedQuantity" || element.Name == Cbc + "CreditedQuantity" || element.Name == Cbc + "BaseQuantity",
                _ => false
            });
            if (!modeled)
                losses.Add(path + "/@" + LossPathName(attribute.Name));
        }
    }

    private static bool IsUblAmountElement(XName name) => name.Namespace == Cbc && name.LocalName is
        "Amount" or "BaseAmount" or "PriceAmount" or "LineExtensionAmount" or "TaxableAmount" or "TaxAmount" or "TaxExclusiveAmount" or
        "TaxInclusiveAmount" or "AllowanceTotalAmount" or "ChargeTotalAmount" or "PrepaidAmount" or "PayableRoundingAmount" or "PayableAmount";

}
