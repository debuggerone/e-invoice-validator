using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static IReadOnlyList<InvoiceIdentifier> ReadCiiAdditionalIdentifiers(XElement party) =>
        party.Elements(Ram + "ID").Skip(1).Select(x => new InvoiceIdentifier(Text(x), null))
            .Concat(party.Elements(Ram + "GlobalID").Skip(1).Select(x => new InvoiceIdentifier(Text(x), (string?)x.Attribute("schemeID")))).ToArray();

    private static InvoiceTaxRepresentative? ReadCiiTaxRepresentative(XElement? party) => party is null ? null : new(
        Text(party.Element(Ram + "Name")), Text(party.Elements(Ram + "SpecifiedTaxRegistration").FirstOrDefault(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "VA")?.Element(Ram + "ID")), ReadCiiAddress(party.Element(Ram + "PostalTradeAddress")));

    private static InvoiceDelivery? ReadCiiDelivery(XElement? party)
    {
        if (party is null)
            return null;
        var id = party.Element(Ram + "GlobalID") ?? party.Element(Ram + "ID");
        return new InvoiceDelivery(Text(party.Element(Ram + "Name")), Text(id), (string?)id?.Attribute("schemeID"), ReadCiiAddress(party.Element(Ram + "PostalTradeAddress")));
    }

    private static InvoicePostalAddress? ReadCiiAddress(XElement? address) => address is null ? null : new(
        Text(address.Element(Ram + "LineOne")), Text(address.Element(Ram + "LineTwo")), Text(address.Element(Ram + "LineThree")),
        Text(address.Element(Ram + "CityName")), Text(address.Element(Ram + "PostcodeCode")), Text(address.Element(Ram + "CountrySubDivisionName")), Text(address.Element(Ram + "CountryID")));

    private static InvoicePayee? ReadCiiPayee(XElement? party)
    {
        if (party is null)
            return null;
        var id = party.Element(Ram + "GlobalID") ?? party.Element(Ram + "ID");
        var legal = party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID");
        return new InvoicePayee(Text(party.Element(Ram + "Name")), Text(id), (string?)id?.Attribute("schemeID"), Text(legal), (string?)legal?.Attribute("schemeID"));
    }

    private static InvoicePaymentCard? ReadCiiCard(XElement? card) => card is null ? null : new(
        Text(card.Element(Ram + "ID")), Text(card.Element(Ram + "CardholderName")));

    private static InvoiceAdditionalPayment ReadCiiAdditionalPayment(XElement node) => new InvoiceAdditionalPayment(ReadCiiPayment(node),
        Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "AccountName")), ReadCiiCard(node.Element(Ram + "ApplicableTradeSettlementFinancialCard")),
        Text(node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "IBANID")) ?? Text(node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "ProprietaryID")))
    {
        Information = RawText(node.Element(Ram + "Information")),
        AccountIsProprietary = node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID") is null && node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID") is not null,
        DebitedAccountIsProprietary = node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "IBANID") is null && node.Element(Ram + "PayerPartyDebtorFinancialAccount")?.Element(Ram + "ProprietaryID") is not null
    };

    private static InvoiceDirectDebit? ReadCiiDebit(XElement? settlement)
    {
        var mandate = Text(settlement?.Element(Ram + "SpecifiedTradePaymentTerms")?.Element(Ram + "DirectDebitMandateID"));
        var accountNode = settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayerPartyDebtorFinancialAccount");
        var account = Text(accountNode?.Element(Ram + "IBANID")) ?? Text(accountNode?.Element(Ram + "ProprietaryID"));
        return mandate is null && account is null ? null : new InvoiceDirectDebit(mandate, account) { AccountIsProprietary = accountNode?.Element(Ram + "IBANID") is null && accountNode?.Element(Ram + "ProprietaryID") is not null };
    }

    private static IReadOnlyList<InvoiceSupportingDocument> ReadCiiSupportingDocuments(XElement? agreement)
    {
        var documents = agreement?.Elements(Ram + "AdditionalReferencedDocument").Where(x => Text(x.Element(Ram + "TypeCode")) == "916").Select(x =>
        {
            var binary = x.Element(Ram + "AttachmentBinaryObject");
            return new InvoiceSupportingDocument(Text(x.Element(Ram + "IssuerAssignedID")), RawText(x.Element(Ram + "Name")),
                Text(x.Element(Ram + "URIID")), DecodeSupportingDocument(binary), (string?)binary?.Attribute("mimeCode"), (string?)binary?.Attribute("filename"));
        }).ToArray() ?? Array.Empty<InvoiceSupportingDocument>();
        ValidateReadSupportingDocuments(documents);
        return documents;
    }

    private static InvoiceReadResult ReadCii(XElement root)
    {
        var context = root.Element(Rsm + "ExchangedDocumentContext");
        var docNode = root.Element(Rsm + "ExchangedDocument");
        var transaction = root.Element(Rsm + "SupplyChainTradeTransaction");
        if (docNode is null || transaction is null)
            return Failure("CII document or transaction is missing.");
        var agreement = transaction.Element(Ram + "ApplicableHeaderTradeAgreement");
        var settlement = transaction.Element(Ram + "ApplicableHeaderTradeSettlement");
        var summation = settlement?.Element(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
        var seller = agreement?.Element(Ram + "SellerTradeParty");
        var buyer = agreement?.Element(Ram + "BuyerTradeParty");
        var id = Text(docNode.Element(Ram + "ID"));
        var date = CiiDate(docNode.Element(Ram + "IssueDateTime")?.Element(Udt + "DateTimeString"));
        var headerNotes = docNode.Elements(Ram + "IncludedNote").Where(x => x.Element(Ram + "Content") is not null).ToArray();
        var model = new InvoiceDocument
        {
            Syntax = InvoiceSyntax.CrossIndustryInvoice,
            CustomizationId = Text(context?.Element(Ram + "GuidelineSpecifiedDocumentContextParameter")?.Element(Ram + "ID")),
            ProcessId = Text(context?.Element(Ram + "BusinessProcessSpecifiedDocumentContextParameter")?.Element(Ram + "ID")),
            Id = id,
            IsCopy = Bool(docNode.Element(Ram + "CopyIndicator")?.Element(Udt + "Indicator")),
            IsTest = Bool(context?.Element(Ram + "TestIndicator")?.Element(Udt + "Indicator")),
            IssueDate = date,
            TaxPointDate = settlement?.Elements(Ram + "ApplicableTradeTax").Select(x => CiiDate(x.Element(Ram + "TaxPointDate")?.Element(Udt + "DateString"))).FirstOrDefault(x => x is not null),
            TaxPointDateCode = settlement?.Elements(Ram + "ApplicableTradeTax").Select(x => CiiTaxPointCode(Text(x.Element(Ram + "DueDateTypeCode")))).FirstOrDefault(x => x is not null),
            DueDate = CiiDate(settlement?.Element(Ram + "SpecifiedTradePaymentTerms")?.Element(Ram + "DueDateDateTime")?.Element(Udt + "DateTimeString")),
            DeliveryDate = CiiDate(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "ActualDeliverySupplyChainEvent")?.Element(Ram + "OccurrenceDateTime")?.Element(Udt + "DateTimeString")),
            PeriodStart = CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "StartDateTime")?.Element(Udt + "DateTimeString")),
            PeriodEnd = CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "EndDateTime")?.Element(Udt + "DateTimeString")),
            TypeCode = Text(docNode.Element(Ram + "TypeCode")),
            CurrencyCode = Text(settlement?.Element(Ram + "InvoiceCurrencyCode")),
            TaxAccountingCurrencyCode = Text(settlement?.Element(Ram + "TaxCurrencyCode")),
            TaxAccountingAmount = AccountingTaxAmount(summation, Text(settlement?.Element(Ram + "InvoiceCurrencyCode")), Text(settlement?.Element(Ram + "TaxCurrencyCode"))),
            BuyerReference = Text(agreement?.Element(Ram + "BuyerReference")),
            BuyerAccountingReference = Text(settlement?.Element(Ram + "ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram + "ID")),
            ProjectReference = Text(agreement?.Element(Ram + "SpecifiedProcuringProject")?.Element(Ram + "ID")),
            ProjectName = Text(agreement?.Element(Ram + "SpecifiedProcuringProject")?.Element(Ram + "Name")),
            TenderReference = Text(agreement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "50")?.Element(Ram + "IssuerAssignedID")),
            InvoicedObjectId = Text(agreement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "IssuerAssignedID")),
            InvoicedObjectScheme = Text(agreement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "ReferenceTypeCode")),
            PurchaseOrderReference = Text(agreement?.Element(Ram + "BuyerOrderReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            SalesOrderReference = Text(agreement?.Element(Ram + "SellerOrderReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ContractReference = Text(agreement?.Element(Ram + "ContractReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            DespatchAdviceReference = Text(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "DespatchAdviceReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ReceivingAdviceReference = Text(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "ReceivingAdviceReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ReferencedInvoiceId = Text(settlement?.Element(Ram + "InvoiceReferencedDocument")?.Element(Ram + "IssuerAssignedID")),
            ReferencedInvoiceDate = CiiDate(settlement?.Element(Ram + "InvoiceReferencedDocument")?.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString")),
            AdditionalInvoiceReferences = settlement?.Elements(Ram + "InvoiceReferencedDocument").Skip(1).Select(x => new InvoiceReference(
                Text(x.Element(Ram + "IssuerAssignedID")),
                CiiDate(x.Element(Ram + "FormattedIssueDateTime")?.Element(Qdt + "DateTimeString")))).ToArray() ?? Array.Empty<InvoiceReference>(),
            Note = EncodeLegacyNote(RawText(headerNotes.FirstOrDefault()?.Element(Ram + "Content")), Text(headerNotes.FirstOrDefault()?.Element(Ram + "SubjectCode"))),
            NoteSubjectCode = Text(headerNotes.FirstOrDefault()?.Element(Ram + "SubjectCode")),
            AdditionalNotes = headerNotes.Skip(1).Select(x => EncodeLegacyNote(RawText(x.Element(Ram + "Content")), Text(x.Element(Ram + "SubjectCode"))) ?? "").ToArray(),
            AdditionalNoteSubjectCodes = NoteCodes(headerNotes.Skip(1).Select(x => Text(x.Element(Ram + "SubjectCode")))),
            SupportingDocuments = ReadCiiSupportingDocuments(agreement),
            Seller = ReadCiiParty(seller),
            Buyer = ReadCiiParty(buyer),
            Payee = ReadCiiPayee(settlement?.Element(Ram + "PayeeTradeParty")),
            TaxRepresentative = ReadCiiTaxRepresentative(agreement?.Element(Ram + "SellerTaxRepresentativeTradeParty")),
            Delivery = ReadCiiDelivery(transaction.Element(Ram + "ApplicableHeaderTradeDelivery")?.Element(Ram + "ShipToTradeParty")),
            Payment = ReadCiiPayment(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")),
            PaymentAccountName = Text(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "AccountName")),
            PaymentAccountIsProprietary = settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID") is null && settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID") is not null,
            PaymentMeansText = RawText(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "Information")),
            AdditionalPayments = settlement?.Elements(Ram + "SpecifiedTradeSettlementPaymentMeans").Skip(1).Select(ReadCiiAdditionalPayment).ToArray() ?? Array.Empty<InvoiceAdditionalPayment>(),
            PaymentCard = ReadCiiCard(settlement?.Element(Ram + "SpecifiedTradeSettlementPaymentMeans")?.Element(Ram + "ApplicableTradeSettlementFinancialCard")),
            DirectDebit = ReadCiiDebit(settlement),
            CreditorIdentifier = Text(settlement?.Element(Ram + "CreditorReferenceID")),
            PaymentReference = Text(settlement?.Element(Ram + "PaymentReference")),
            PaymentTerms = Text(settlement?.Element(Ram + "SpecifiedTradePaymentTerms")?.Element(Ram + "Description")),
            Lines = transaction.Elements(Ram + "IncludedSupplyChainTradeLineItem").Select(ReadCiiLine).ToArray(),
            Adjustments = settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge").Select(ReadCiiAdjustment).ToArray() ?? Array.Empty<InvoiceAdjustment>(),
            TaxSubtotals = settlement?.Elements(Ram + "ApplicableTradeTax").Select(x => new InvoiceTaxSubtotal(
                Text(x.Element(Ram + "CategoryCode")), Decimal(x.Element(Ram + "RateApplicablePercent")),
                Decimal(x.Element(Ram + "BasisAmount")), Decimal(x.Element(Ram + "CalculatedAmount")), Text(x.Element(Ram + "TypeCode")),
                Text(x.Element(Ram + "ExemptionReasonCode")), Text(x.Element(Ram + "ExemptionReason")))
            {
                HasIndividualTaxPoint = true,
                TaxPointDate = CiiDate(x.Element(Ram + "TaxPointDate")?.Element(Udt + "DateString")),
                TaxPointDateCode = CiiTaxPointCode(Text(x.Element(Ram + "DueDateTypeCode")))
            }).ToArray() ?? Array.Empty<InvoiceTaxSubtotal>(),
            Totals = summation is null ? null : new InvoiceTotals(
                CiiAmount(summation, "LineTotalAmount"), CiiAmount(summation, "TaxBasisTotalAmount"), DocumentTaxAmount(summation, Text(settlement?.Element(Ram + "InvoiceCurrencyCode"))),
                CiiAmount(summation, "GrandTotalAmount"), CiiAmount(summation, "AllowanceTotalAmount"), CiiAmount(summation, "ChargeTotalAmount"), CiiAmount(summation, "TotalPrepaidAmount"), CiiAmount(summation, "RoundingAmount"),
                CiiAmount(summation, "DuePayableAmount"))
        };
        var unsupported = new List<string>();
        var extensions = IsExtendedProfile(model.CustomizationId) ? new List<InvoiceExtension>() : null;
        if (extensions is not null && root.DescendantsAndSelf().Take(100_001).Count() > 100_000)
            throw new FormatException("CII EXTENDED element count exceeds the limit.");
        CollectCiiLosses(root, unsupported, "/CrossIndustryInvoice", model.CurrencyCode, extensions);
        RecordDecimalLosses(root, unsupported);
        return new(model with
        {
            Extensions = extensions?.ToArray() ?? Array.Empty<InvoiceExtension>()
        }, unsupported.Distinct(StringComparer.Ordinal).ToArray(), Array.Empty<Issue>());
    }

    private static InvoicePayment? ReadCiiPayment(XElement? node)
    {
        if (node is null)
            return null;
        var type = Text(node.Element(Ram + "TypeCode"));
        var account = Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "IBANID")) ?? Text(node.Element(Ram + "PayeePartyCreditorFinancialAccount")?.Element(Ram + "ProprietaryID"));
        var institution = Text(node.Element(Ram + "PayeeSpecifiedCreditorFinancialInstitution")?.Element(Ram + "BICID"));
        return type is null && account is null && institution is null ? null : new InvoicePayment(type, account, institution);
    }

    private static InvoiceAdjustment ReadCiiAdjustment(XElement element)
    {
        var tax = element.Element(Ram + "CategoryTradeTax");
        return new InvoiceAdjustment(Bool(element.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator")),
            Decimal(element.Element(Ram + "ActualAmount")), Decimal(element.Element(Ram + "BasisAmount")),
            Decimal(element.Element(Ram + "CalculationPercent")), Text(element.Element(Ram + "ReasonCode")), Text(element.Element(Ram + "Reason")),
            Text(tax?.Element(Ram + "CategoryCode")), Decimal(tax?.Element(Ram + "RateApplicablePercent")), Text(tax?.Element(Ram + "TypeCode")));
    }

    private static InvoiceLine ReadCiiLine(XElement line)
    {
        var documentLine = line.Element(Ram + "AssociatedDocumentLineDocument");
        var product = line.Element(Ram + "SpecifiedTradeProduct");
        var agreement = line.Element(Ram + "SpecifiedLineTradeAgreement");
        var price = agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "ChargeAmount");
        var delivery = line.Element(Ram + "SpecifiedLineTradeDelivery")?.Element(Ram + "BilledQuantity");
        var settlement = line.Element(Ram + "SpecifiedLineTradeSettlement");
        var amount = settlement?.Element(Ram + "SpecifiedTradeSettlementLineMonetarySummation")?.Element(Ram + "LineTotalAmount");
        var tax = settlement?.Element(Ram + "ApplicableTradeTax");
        return new InvoiceLine(Text(documentLine?.Element(Ram + "LineID")), Text(product?.Element(Ram + "Name")),
            Decimal(delivery), (string?)delivery?.Attribute("unitCode"), Decimal(price), Decimal(amount),
            Text(tax?.Element(Ram + "CategoryCode")), Decimal(tax?.Element(Ram + "RateApplicablePercent")), Text(tax?.Element(Ram + "TypeCode")),
            settlement?.Elements(Ram + "SpecifiedTradeAllowanceCharge").Any() == true
                ? settlement!.Elements(Ram + "SpecifiedTradeAllowanceCharge").Select(ReadCiiAdjustment).ToArray() : null,
            Decimal(agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "BasisQuantity") ?? agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity")),
            (string?)(agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "BasisQuantity") ?? agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity"))?.Attribute("unitCode"),
            Text(product?.Element(Ram + "Description")), Text(product?.Element(Ram + "SellerAssignedID")), Text(product?.Element(Ram + "BuyerAssignedID")),
            Text(product?.Element(Ram + "GlobalID")), (string?)product?.Element(Ram + "GlobalID")?.Attribute("schemeID"),
            Text(agreement?.Element(Ram + "BuyerOrderReferencedDocument")?.Element(Ram + "LineID")),
            Text(documentLine?.Elements(Ram + "IncludedNote").FirstOrDefault(x => x.Element(Ram + "Content") is not null)?.Element(Ram + "Content")),
            Text(product?.Element(Ram + "OriginTradeCountry")?.Element(Ram + "ID")), ReadCiiClassifications(product),
            Text(settlement?.Element(Ram + "ReceivableSpecifiedTradeAccountingAccount")?.Element(Ram + "ID")),
            CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "StartDateTime")?.Element(Udt + "DateTimeString")),
            CiiDate(settlement?.Element(Ram + "BillingSpecifiedPeriod")?.Element(Ram + "EndDateTime")?.Element(Udt + "DateTimeString")))
        {
            Attributes = product?.Elements(Ram + "ApplicableProductCharacteristic").Select(x => new InvoiceItemAttribute(RawText(x.Element(Ram + "Description")), RawText(x.Element(Ram + "Value")))).ToArray() ?? Array.Empty<InvoiceItemAttribute>(),
            GrossUnitPrice = Decimal(agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "ChargeAmount")),
            HasSeparateGrossPriceBase = agreement?.Element(Ram + "GrossPriceProductTradePrice") is not null,
            GrossPriceBaseQuantity = Decimal(agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity")),
            GrossPriceBaseUnitCode = (string?)agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity")?.Attribute("unitCode"),
            SuppressNetPriceBase = agreement?.Element(Ram + "NetPriceProductTradePrice")?.Element(Ram + "BasisQuantity") is null && agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "BasisQuantity") is not null,
            PriceDiscountAmount = Decimal(agreement?.Element(Ram + "GrossPriceProductTradePrice")?.Element(Ram + "AppliedTradeAllowanceCharge")?.Element(Ram + "ActualAmount")),
            InvoicedObjectId = Text(settlement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "IssuerAssignedID")),
            InvoicedObjectScheme = Text(settlement?.Elements(Ram + "AdditionalReferencedDocument").FirstOrDefault(x => Text(x.Element(Ram + "TypeCode")) == "130")?.Element(Ram + "ReferenceTypeCode"))
        };
    }

    private static IReadOnlyList<InvoiceItemClassification>? ReadCiiClassifications(XElement? product)
    {
        var codes = product?.Elements(Ram + "DesignatedProductClassification").Select(x => x.Element(Ram + "ClassCode")).ToArray();
        return codes is { Length: > 0 } ? codes.Select(x => new InvoiceItemClassification(Text(x), (string?)x?.Attribute("listID"), (string?)x?.Attribute("listVersionID"))).ToArray() : null;
    }

    private static InvoiceParty? ReadCiiParty(XElement? party)
    {
        if (party is null)
            return null;
        var uri = party.Element(Ram + "URIUniversalCommunication")?.Element(Ram + "URIID");
        var address = party.Element(Ram + "PostalTradeAddress");
        return new InvoiceParty(Text(party.Element(Ram + "Name")), Text(uri), (string?)uri?.Attribute("schemeID"),
            Text(party.Elements(Ram + "SpecifiedTaxRegistration").FirstOrDefault(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "VA")?.Element(Ram + "ID")),
            Text(address?.Element(Ram + "CountryID")), Text(address?.Element(Ram + "LineOne")), Text(address?.Element(Ram + "LineTwo")),
            Text(address?.Element(Ram + "CityName")), Text(address?.Element(Ram + "PostcodeCode")), Text(address?.Element(Ram + "CountrySubDivisionName")),
            Text(party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID")), (string?)party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "ID")?.Attribute("schemeID"),
            Text(party.Element(Ram + "DefinedTradeContact")?.Element(Ram + "PersonName")),
            Text(party.Element(Ram + "DefinedTradeContact")?.Element(Ram + "TelephoneUniversalCommunication")?.Element(Ram + "CompleteNumber")),
            Text(party.Element(Ram + "DefinedTradeContact")?.Element(Ram + "EmailURIUniversalCommunication")?.Element(Ram + "URIID")),
            Text(address?.Element(Ram + "LineThree")), Text(party.Element(Ram + "GlobalID")), (string?)party.Element(Ram + "GlobalID")?.Attribute("schemeID"),
            Text(party.Element(Ram + "SpecifiedLegalOrganization")?.Element(Ram + "TradingBusinessName")), Text(party.Element(Ram + "Description")), Text(party.Element(Ram + "ID")))
        {
            TaxRegistrationId = Text(party.Elements(Ram + "SpecifiedTaxRegistration").FirstOrDefault(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "FC")?.Element(Ram + "ID")),
            TaxRegistrationScheme = party.Elements(Ram + "SpecifiedTaxRegistration").Any(x => (string?)x.Element(Ram + "ID")?.Attribute("schemeID") == "FC") ? "FC" : null,
            AdditionalIdentifiers = ReadCiiAdditionalIdentifiers(party)
        };
    }

    private static void CaptureCiiExtension(List<InvoiceExtension> extensions, XElement element, string sourcePath)
    {
        if (extensions.Count >= 10_000)
            throw new FormatException("CII extension count exceeds the limit.");
        var parent = element.Parent ?? throw new FormatException("CII extension has no parent.");
        var position = parent.Elements().TakeWhile(x => !ReferenceEquals(x, element)).Count();
        var count = 0;
        extensions.Add(new InvoiceExtension(sourcePath, SourcePath(parent), position, CaptureNode(element, ref count, 0), null) { ParentSignature = CiiAnchorSignature(parent), ParentElementOrder = parent.Elements().Select(x => x.Name.ToString()).ToArray() });
    }

    private static InvoiceExtensionNode CaptureNode(XElement element, ref int count, int depth)
    {
        if (++count > 100_000 || depth > 128)
            throw new FormatException("CII extension structure exceeds the limit.");
        var attributes = element.Attributes().Where(x => !x.IsNamespaceDeclaration)
            .Select(x => new InvoiceExtensionAttribute(x.Name.NamespaceName, x.Name.LocalName, x.Value)).ToArray();
        var content = new List<InvoiceExtensionContent>();
        foreach (var item in element.Nodes())
        {
            if (item is XElement child)
                content.Add(new InvoiceExtensionContent(null, CaptureNode(child, ref count, depth + 1)));
            else if (item is XText text)
                content.Add(new InvoiceExtensionContent(text.Value, null));
            else
                throw new FormatException("Unsupported CII extension content.");
        }
        return new InvoiceExtensionNode(element.Name.NamespaceName, element.Name.LocalName, attributes, content);
    }

}
