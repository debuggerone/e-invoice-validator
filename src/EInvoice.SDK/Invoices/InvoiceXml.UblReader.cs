using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static InvoiceReadResult ReadUbl(XElement root, InvoiceSyntax syntax)
    {
        var unsupported = new List<string>();
        CollectUblLosses(root, syntax, unsupported, "/" + root.Name.LocalName, Text(root.Element(Cbc + "DocumentCurrencyCode")));

        var parties = ReadUblParties(root);
        var linesName = syntax == InvoiceSyntax.UblInvoice ? Cac + "InvoiceLine" : Cac + "CreditNoteLine";
        var lines = root.Elements(linesName).Select(ReadUblLine).ToArray();
        var documentCurrency = Text(root.Element(Cbc + "DocumentCurrencyCode"));
        var taxCurrency = Text(root.Element(Cbc + "TaxCurrencyCode"));
        var taxTotals = root.Elements(Cac + "TaxTotal").ToArray();
        var taxTotal = taxTotals.FirstOrDefault(x => IsAmountCurrency(x.Element(Cbc + "TaxAmount"), documentCurrency, allowMissing: true));
        var accountingTaxTotal = taxCurrency is null || taxCurrency == documentCurrency ? null : taxTotals.FirstOrDefault(x => IsAmountCurrency(x.Element(Cbc + "TaxAmount"), taxCurrency, allowMissing: false));
        var tax = taxTotal?.Elements(Cac + "TaxSubtotal").Select(ReadUblTax).ToArray() ?? Array.Empty<InvoiceTaxSubtotal>();
        var totals = root.Element(Cac + "LegalMonetaryTotal");
        var taxAmount = Amount(taxTotal?.Element(Cbc + "TaxAmount"));
        var doc = new InvoiceDocument
        {
            Syntax = syntax,
            CustomizationId = Text(root.Element(Cbc + "CustomizationID")),
            ProcessId = Text(root.Element(Cbc + "ProfileID")),
            Id = Text(root.Element(Cbc + "ID")),
            IsCopy = Bool(root.Element(Cbc + "CopyIndicator")),
            IssueDate = Date(root.Element(Cbc + "IssueDate")),
            TaxPointDate = Date(root.Element(Cbc + "TaxPointDate")),
            TaxPointDateCode = Text(root.Element(Cac + "InvoicePeriod")?.Element(Cbc + "DescriptionCode")),
            DueDate = syntax == InvoiceSyntax.UblCreditNote ? Date(root.Elements(Cac + "PaymentMeans").Select(x => x.Element(Cbc + "PaymentDueDate")).FirstOrDefault(x => x is not null)) : Date(root.Element(Cbc + "DueDate")),
            DeliveryDate = Date(root.Element(Cac + "Delivery")?.Element(Cbc + "ActualDeliveryDate")),
            PeriodStart = Date(root.Element(Cac + "InvoicePeriod")?.Element(Cbc + "StartDate")),
            PeriodEnd = Date(root.Element(Cac + "InvoicePeriod")?.Element(Cbc + "EndDate")),
            TypeCode = Text(root.Element(Cbc + (syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"))),
            CurrencyCode = Text(root.Element(Cbc + "DocumentCurrencyCode")),
            TaxAccountingCurrencyCode = taxCurrency,
            TaxAccountingAmount = Amount(accountingTaxTotal?.Element(Cbc + "TaxAmount")),
            BuyerReference = Text(root.Element(Cbc + "BuyerReference")),
            BuyerAccountingReference = Text(root.Element(Cbc + "AccountingCost")),
            ProjectReference = Text(root.Element(Cac + "ProjectReference")?.Element(Cbc + "ID")) ?? Text(root.Elements(Cac + "AdditionalDocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "50")?.Element(Cbc + "ID")),
            TenderReference = Text(root.Element(Cac + "OriginatorDocumentReference")?.Element(Cbc + "ID")),
            InvoicedObjectId = Text(root.Elements(Cac + "AdditionalDocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")),
            InvoicedObjectScheme = (string?)root.Elements(Cac + "AdditionalDocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")?.Attribute("schemeID"),
            PurchaseOrderReference = Text(root.Element(Cac + "OrderReference")?.Element(Cbc + "ID")),
            SalesOrderReference = Text(root.Element(Cac + "OrderReference")?.Element(Cbc + "SalesOrderID")),
            ContractReference = Text(root.Element(Cac + "ContractDocumentReference")?.Element(Cbc + "ID")),
            DespatchAdviceReference = Text(root.Element(Cac + "DespatchDocumentReference")?.Element(Cbc + "ID")),
            ReceivingAdviceReference = Text(root.Element(Cac + "ReceiptDocumentReference")?.Element(Cbc + "ID")),
            ReferencedInvoiceId = Text(root.Element(Cac + "BillingReference")?.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID")),
            ReferencedInvoiceDate = Date(root.Element(Cac + "BillingReference")?.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "IssueDate")),
            AdditionalInvoiceReferences = root.Elements(Cac + "BillingReference").Skip(1).Select(x => new InvoiceReference(
                Text(x.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "ID")),
                Date(x.Element(Cac + "InvoiceDocumentReference")?.Element(Cbc + "IssueDate")))).ToArray(),
            Note = RawText(root.Element(Cbc + "Note")),
            NoteSubjectCode = DecodeUblNote(RawText(root.Element(Cbc + "Note"))).Subject,
            AdditionalNotes = root.Elements(Cbc + "Note").Skip(1).Select(x => RawText(x) ?? "").ToArray(),
            AdditionalNoteSubjectCodes = NoteCodes(root.Elements(Cbc + "Note").Skip(1).Select(x => DecodeUblNote(RawText(x)).Subject)),
            SupportingDocuments = ReadUblSupportingDocuments(root),
            Seller = parties.Seller,
            Buyer = parties.Buyer,
            Payee = ReadUblPayee(root.Element(Cac + "PayeeParty")),
            TaxRepresentative = ReadUblTaxRepresentative(root.Element(Cac + "TaxRepresentativeParty")),
            Delivery = ReadUblDelivery(root.Element(Cac + "Delivery")),
            Payment = ReadUblPayment(root.Element(Cac + "PaymentMeans")),
            PaymentAccountName = Text(root.Element(Cac + "PaymentMeans")?.Element(Cac + "PayeeFinancialAccount")?.Element(Cbc + "Name")),
            PaymentMeansText = RawText(root.Element(Cac + "PaymentMeans")?.Element(Cbc + "InstructionNote")),
            AdditionalPayments = root.Elements(Cac + "PaymentMeans").Skip(1).Select(ReadUblAdditionalPayment).ToArray(),
            PaymentCard = ReadUblCard(root.Element(Cac + "PaymentMeans")?.Element(Cac + "CardAccount")),
            DirectDebit = ReadUblDebit(root.Element(Cac + "PaymentMeans")?.Element(Cac + "PaymentMandate")),
            CreditorIdentifier = UblCreditorId(root).Id,
            CreditorIdentifierParty = UblCreditorId(root).Party,
            PaymentReference = Text(root.Element(Cac + "PaymentMeans")?.Element(Cbc + "PaymentID")),
            PaymentTerms = Text(root.Element(Cac + "PaymentTerms")?.Element(Cbc + "Note")),
            Lines = lines,
            Adjustments = root.Elements(Cac + "AllowanceCharge").Select(ReadUblAdjustment).ToArray(),
            TaxSubtotals = tax,
            Totals = totals is null ? null : new InvoiceTotals(
                Amount(totals.Element(Cbc + "LineExtensionAmount")), Amount(totals.Element(Cbc + "TaxExclusiveAmount")), taxAmount,
                Amount(totals.Element(Cbc + "TaxInclusiveAmount")), Amount(totals.Element(Cbc + "AllowanceTotalAmount")),
                Amount(totals.Element(Cbc + "ChargeTotalAmount")), Amount(totals.Element(Cbc + "PrepaidAmount")),
                Amount(totals.Element(Cbc + "PayableRoundingAmount")), Amount(totals.Element(Cbc + "PayableAmount")))
        };
        RecordDecimalLosses(root, unsupported);
        return new(doc, unsupported, Array.Empty<Issue>());
    }

    private static (InvoiceParty? Seller, InvoiceParty? Buyer) ReadUblParties(XElement root) =>
        (ReadUblParty(root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party")),
         ReadUblParty(root.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party")));

    private static InvoiceParty? ReadUblParty(XElement? party)
    {
        if (party is null)
            return null;
        var address = party.Element(Cac + "PostalAddress");
        return new InvoiceParty(
            Text(party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "RegistrationName")),
            Text(party.Element(Cbc + "EndpointID")), (string?)party.Element(Cbc + "EndpointID")?.Attribute("schemeID"),
            Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) == "VAT")?.Element(Cbc + "CompanyID")),
            Text(address?.Element(Cac + "Country")?.Element(Cbc + "IdentificationCode")),
            Text(address?.Element(Cbc + "StreetName")), Text(address?.Element(Cbc + "AdditionalStreetName")),
            Text(address?.Element(Cbc + "CityName")), Text(address?.Element(Cbc + "PostalZone")), Text(address?.Element(Cbc + "CountrySubentity")),
            Text(party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID")), (string?)party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID")?.Attribute("schemeID"),
            Text(party.Element(Cac + "Contact")?.Element(Cbc + "Name")), Text(party.Element(Cac + "Contact")?.Element(Cbc + "Telephone")), Text(party.Element(Cac + "Contact")?.Element(Cbc + "ElectronicMail")),
            Text(address?.Element(Cac + "AddressLine")?.Element(Cbc + "Line")),
            Text(party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && x.Attribute("schemeID") is not null && (string?)x.Attribute("schemeID") != "SEPA")),
            (string?)party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && x.Attribute("schemeID") is not null && (string?)x.Attribute("schemeID") != "SEPA")?.Attribute("schemeID"),
            Text(party.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyLegalForm")),
            Text(party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && x.Attribute("schemeID") is null)))
        {
            TaxRegistrationId = Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is { } code && code != "VAT")?.Element(Cbc + "CompanyID")),
            TaxRegistrationScheme = Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) is { } code && code != "VAT")?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")),
            AdditionalIdentifiers = ReadUblAdditionalIdentifiers(party)
        };
    }

    private static IReadOnlyList<InvoiceIdentifier> ReadUblAdditionalIdentifiers(XElement party)
    {
        var ids = party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID"))
            .Where(x => x is not null && (string?)x.Attribute("schemeID") != "SEPA").ToArray();
        return ids.Where(x => x!.Attribute("schemeID") is null).Skip(1).Concat(ids.Where(x => x!.Attribute("schemeID") is not null).Skip(1))
            .Select(x => new InvoiceIdentifier(Text(x), (string?)x?.Attribute("schemeID"))).ToArray();
    }

    private static InvoicePayee? ReadUblPayee(XElement? party)
    {
        if (party is null)
            return null;
        var id = party.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).FirstOrDefault(x => x is not null && (string?)x.Attribute("schemeID") != "SEPA");
        var legal = party.Element(Cac + "PartyLegalEntity")?.Element(Cbc + "CompanyID");
        return new InvoicePayee(Text(party.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(id), (string?)id?.Attribute("schemeID"), Text(legal), (string?)legal?.Attribute("schemeID"));
    }

    private static InvoiceDelivery? ReadUblDelivery(XElement? delivery)
    {
        var location = delivery?.Element(Cac + "DeliveryLocation");
        var party = delivery?.Element(Cac + "DeliveryParty");
        if (location is null && party is null)
            return null;
        var id = location?.Element(Cbc + "ID");
        return new InvoiceDelivery(Text(party?.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(id), (string?)id?.Attribute("schemeID"), ReadUblAddress(location?.Element(Cac + "Address")));
    }

    private static InvoiceTaxRepresentative? ReadUblTaxRepresentative(XElement? party) => party is null ? null : new(
        Text(party.Element(Cac + "PartyName")?.Element(Cbc + "Name")), Text(party.Elements(Cac + "PartyTaxScheme").FirstOrDefault(x => Text(x.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")) == "VAT")?.Element(Cbc + "CompanyID")), ReadUblAddress(party.Element(Cac + "PostalAddress")));

    private static InvoicePostalAddress? ReadUblAddress(XElement? address) => address is null ? null : new(
        Text(address.Element(Cbc + "StreetName")), Text(address.Element(Cbc + "AdditionalStreetName")), Text(address.Element(Cac + "AddressLine")?.Element(Cbc + "Line")),
        Text(address.Element(Cbc + "CityName")), Text(address.Element(Cbc + "PostalZone")), Text(address.Element(Cbc + "CountrySubentity")), Text(address.Element(Cac + "Country")?.Element(Cbc + "IdentificationCode")));

    private static InvoicePayment? ReadUblPayment(XElement? node)
    {
        if (node is null)
            return null;
        var account = node.Element(Cac + "PayeeFinancialAccount");
        var code = Text(node.Element(Cbc + "PaymentMeansCode"));
        var accountId = Text(account?.Element(Cbc + "ID"));
        var institution = Text(account?.Element(Cac + "FinancialInstitutionBranch")?.Element(Cbc + "ID"));
        return code is null && accountId is null && institution is null ? null : new InvoicePayment(code, accountId, institution);
    }

    private static InvoicePaymentCard? ReadUblCard(XElement? card) => card is null ? null : new(
        Text(card.Element(Cbc + "PrimaryAccountNumberID")), Text(card.Element(Cbc + "HolderName")));

    private static InvoiceAdditionalPayment ReadUblAdditionalPayment(XElement node) => new InvoiceAdditionalPayment(ReadUblPayment(node),
        Text(node.Element(Cac + "PayeeFinancialAccount")?.Element(Cbc + "Name")), ReadUblCard(node.Element(Cac + "CardAccount")), Text(node.Element(Cac + "PaymentMandate")?.Element(Cac + "PayerFinancialAccount")?.Element(Cbc + "ID")))
    {
        Information = RawText(node.Element(Cbc + "InstructionNote")),
        PaymentReference = Text(node.Element(Cbc + "PaymentID")),
        MandateId = Text(node.Element(Cac + "PaymentMandate")?.Element(Cbc + "ID"))
    };

    private static InvoiceDirectDebit? ReadUblDebit(XElement? mandate) => mandate is null ? null : new(
        Text(mandate.Element(Cbc + "ID")), Text(mandate.Element(Cac + "PayerFinancialAccount")?.Element(Cbc + "ID")));

    private static IEnumerable<(string? Id, CreditorParty Party)> UblCreditorIdentifiers(XElement root)
    {
        foreach (var id in root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party")?.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).Where(x => (string?)x?.Attribute("schemeID") == "SEPA") ?? Enumerable.Empty<XElement?>())
            yield return (Text(id), CreditorParty.Seller);
        foreach (var id in root.Element(Cac + "PayeeParty")?.Elements(Cac + "PartyIdentification").Select(x => x.Element(Cbc + "ID")).Where(x => (string?)x?.Attribute("schemeID") == "SEPA") ?? Enumerable.Empty<XElement?>())
            yield return (Text(id), CreditorParty.Payee);
    }

    private static (string? Id, CreditorParty? Party) UblCreditorId(XElement root)
    {
        var matches = UblCreditorIdentifiers(root).ToArray();
        return matches.Length == 0 ? (null, null) : (matches[0].Id, matches[0].Party);
    }

    private static InvoiceAdjustment ReadUblAdjustment(XElement element)
    {
        var tax = element.Element(Cac + "TaxCategory");
        return new InvoiceAdjustment(Bool(element.Element(Cbc + "ChargeIndicator")), Amount(element.Element(Cbc + "Amount")),
            Amount(element.Element(Cbc + "BaseAmount")), Decimal(element.Element(Cbc + "MultiplierFactorNumeric")),
            Text(element.Element(Cbc + "AllowanceChargeReasonCode")), Text(element.Element(Cbc + "AllowanceChargeReason")),
            Text(tax?.Element(Cbc + "ID")), Decimal(tax?.Element(Cbc + "Percent")), Text(tax?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")));
    }

    private static IReadOnlyList<InvoiceSupportingDocument> ReadUblSupportingDocuments(XElement root)
    {
        var documents = root.Elements(Cac + "AdditionalDocumentReference").Where(x => x.Element(Cbc + "DocumentTypeCode") is null).Select(x =>
        {
            var attachment = x.Element(Cac + "Attachment");
            var binary = attachment?.Element(Cbc + "EmbeddedDocumentBinaryObject");
            return new InvoiceSupportingDocument(Text(x.Element(Cbc + "ID")), RawText(x.Element(Cbc + "DocumentDescription")),
                Text(attachment?.Element(Cac + "ExternalReference")?.Element(Cbc + "URI")), DecodeSupportingDocument(binary),
                (string?)binary?.Attribute("mimeCode"), (string?)binary?.Attribute("filename"));
        }).ToArray();
        ValidateReadSupportingDocuments(documents);
        return documents;
    }

    private static (string? Content, string? Subject) DecodeUblNote(string? text)
    {
        if (text is { Length: >= 5 } && text[0] == '#' && text[4] == '#' && text.AsSpan(1, 3).ToString().All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9'))
            return (text[5..], text.Substring(1, 3));
        return (text, null);
    }

    private static InvoiceLine ReadUblLine(XElement line)
    {
        var quantity = line.Element(Cbc + (line.Name == Cac + "CreditNoteLine" ? "CreditedQuantity" : "InvoicedQuantity"));
        var tax = line.Element(Cac + "Item")?.Element(Cac + "ClassifiedTaxCategory");
        return new InvoiceLine(Text(line.Element(Cbc + "ID")), Text(line.Element(Cac + "Item")?.Element(Cbc + "Name")),
            Decimal(quantity), (string?)quantity?.Attribute("unitCode"), Amount(line.Element(Cac + "Price")?.Element(Cbc + "PriceAmount")),
            Amount(line.Element(Cbc + "LineExtensionAmount")), Text(tax?.Element(Cbc + "ID")), Decimal(tax?.Element(Cbc + "Percent")),
            Text(tax?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")),
            line.Elements(Cac + "AllowanceCharge").Any() ? line.Elements(Cac + "AllowanceCharge").Select(ReadUblAdjustment).ToArray() : null,
            Decimal(line.Element(Cac + "Price")?.Element(Cbc + "BaseQuantity")),
            (string?)line.Element(Cac + "Price")?.Element(Cbc + "BaseQuantity")?.Attribute("unitCode"),
            Text(line.Element(Cac + "Item")?.Element(Cbc + "Description")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "SellersItemIdentification")?.Element(Cbc + "ID")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "BuyersItemIdentification")?.Element(Cbc + "ID")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "StandardItemIdentification")?.Element(Cbc + "ID")),
            (string?)line.Element(Cac + "Item")?.Element(Cac + "StandardItemIdentification")?.Element(Cbc + "ID")?.Attribute("schemeID"),
            Text(line.Element(Cac + "OrderLineReference")?.Element(Cbc + "LineID")), Text(line.Element(Cbc + "Note")),
            Text(line.Element(Cac + "Item")?.Element(Cac + "OriginCountry")?.Element(Cbc + "IdentificationCode")),
            ReadUblClassifications(line.Element(Cac + "Item")), Text(line.Element(Cbc + "AccountingCost")),
            Date(line.Element(Cac + "InvoicePeriod")?.Element(Cbc + "StartDate")), Date(line.Element(Cac + "InvoicePeriod")?.Element(Cbc + "EndDate")))
        {
            Attributes = line.Element(Cac + "Item")?.Elements(Cac + "AdditionalItemProperty").Select(x => new InvoiceItemAttribute(RawText(x.Element(Cbc + "Name")), RawText(x.Element(Cbc + "Value")))).ToArray() ?? Array.Empty<InvoiceItemAttribute>(),
            GrossUnitPrice = Amount(line.Element(Cac + "Price")?.Element(Cac + "AllowanceCharge")?.Element(Cbc + "BaseAmount")),
            PriceDiscountAmount = Amount(line.Element(Cac + "Price")?.Element(Cac + "AllowanceCharge")?.Element(Cbc + "Amount")),
            InvoicedObjectId = Text(line.Elements(Cac + "DocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")),
            InvoicedObjectScheme = (string?)line.Elements(Cac + "DocumentReference").FirstOrDefault(x => Text(x.Element(Cbc + "DocumentTypeCode")) == "130")?.Element(Cbc + "ID")?.Attribute("schemeID")
        };
    }

    private static IReadOnlyList<InvoiceItemClassification>? ReadUblClassifications(XElement? item)
    {
        var codes = item?.Elements(Cac + "CommodityClassification").Select(x => x.Element(Cbc + "ItemClassificationCode")).ToArray();
        return codes is { Length: > 0 } ? codes.Select(x => new InvoiceItemClassification(Text(x), (string?)x?.Attribute("listID"), (string?)x?.Attribute("listVersionID"))).ToArray() : null;
    }

    private static InvoiceTaxSubtotal ReadUblTax(XElement subtotal)
    {
        var category = subtotal.Element(Cac + "TaxCategory");
        return new InvoiceTaxSubtotal(Text(category?.Element(Cbc + "ID")), Decimal(category?.Element(Cbc + "Percent")),
            Amount(subtotal.Element(Cbc + "TaxableAmount")), Amount(subtotal.Element(Cbc + "TaxAmount")),
            Text(category?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")), Text(category?.Element(Cbc + "TaxExemptionReasonCode")),
            Text(category?.Element(Cbc + "TaxExemptionReason")));
    }

}
