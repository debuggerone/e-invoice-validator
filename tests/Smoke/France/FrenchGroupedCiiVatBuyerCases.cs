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
        {
            PartySchemesByInvoice = new Dictionary<string, FrenchGroupedReportingPartySchemes15> { ["INV-1"] = new(BuyerIdScheme: "0223") },
            HeaderNoteOccurrencesByInvoice = new Dictionary<string, IReadOnlyDictionary<int, bool>> { ["INV-1"] = new Dictionary<int, bool> { [0] = true } }
        };
        var report = FrenchGroupedInvoiceReporting15.Create(bytes, context);
        var reportXml = report.Documents.Count == 1 ? XDocument.Parse(Encoding.UTF8.GetString(report.Documents[0].Document.Xml)) : null;
        var noScheme = FrenchGroupedInvoiceReporting15.Create(bytes, context with { PartySchemesByInvoice = null });
        var unit = FrenchGroupedUnitInvoiceBuilder15.Create(bytes).Single();
        var unitBuyer = XDocument.Parse(Encoding.UTF8.GetString(unit.Xml)).Descendants(ram + "BuyerTradeParty").Single();
        var extended = new XDocument(source);
        var extendedAgreement = extended.Descendants(ram + "ApplicableHeaderTradeAgreement").Single();
        var extendedBuyer = extendedAgreement.Element(ram + "BuyerTradeParty")!;
        extendedBuyer.AddAfterSelf(new XElement(ram + "SalesAgentTradeParty", new XElement(ram + "Name", "Agent")),
            new XElement(ram + "BuyerTaxRepresentativeTradeParty", new XElement(ram + "Name", "Representative")),
            new XElement(ram + "ProductEndUserTradeParty", new XElement(ram + "Name", "End user")),
            new XElement(ram + "ApplicableTradeDeliveryTerms", new XElement(ram + "DeliveryTypeCode", "DAP")),
            new XElement(ram + "QuotationReferencedDocument", new XElement(ram + "IssuerAssignedID", "Q1")),
            new XElement(ram + "BuyerAgentTradeParty", new XElement(ram + "Name", "Buyer agent")),
            new XElement(ram + "UltimateCustomerOrderReferencedDocument", new XElement(ram + "IssuerAssignedID", "U1")));
        var extendedBytes = Encoding.UTF8.GetBytes(extended.ToString(SaveOptions.DisableFormatting));
        var extendedContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(SHA256.HashData(extendedBytes)), new Dictionary<string, bool>())
        { AdditionalCiiAgreementFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = true } };
        var extendedUnit = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(extendedBytes, extendedContext).Single();
        var extendedOutput = XDocument.Parse(Encoding.UTF8.GetString(extendedUnit.Xml)).Descendants(ram + "ApplicableHeaderTradeAgreement").Single();
        var extendedNames = new[] { "SalesAgentTradeParty", "BuyerTaxRepresentativeTradeParty", "ProductEndUserTradeParty", "ApplicableTradeDeliveryTerms", "QuotationReferencedDocument", "BuyerAgentTradeParty", "UltimateCustomerOrderReferencedDocument" };
        check(extendedNames.All(name => XNode.DeepEquals(extendedAgreement.Element(ram + name), extendedOutput.Element(ram + name))) &&
            extendedOutput.Elements().Where(e => extendedNames.Contains(e.Name.LocalName)).Select(e => e.Name.LocalName).SequenceEqual(extendedNames),
            "Grouped CII unit retains allocated extended agreement fields in schema order");
        var rejectedExtended = FrenchGroupedMappingResultBuilder15.CreateUnits(extendedBytes);
        check(!rejectedExtended.Complete && rejectedExtended.Documents.Count == 0, "Grouped CII agreement fields require allocation");
        var omittedExtended = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(extendedBytes, extendedContext with
        { AdditionalCiiAgreementFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = false } }).Single();
        check(!XDocument.Parse(Encoding.UTF8.GetString(omittedExtended.Xml)).Descendants(ram + "SalesAgentTradeParty").Any(),
            "Grouped CII agreement allocation can exclude the fields");
        var settlementSource = new XDocument(source);
        var headerSettlement = settlementSource.Descendants(ram + "ApplicableHeaderTradeSettlement").Single();
        headerSettlement.Element(ram + "InvoiceCurrencyCode")!.AddAfterSelf(
            new XElement(ram + "InvoiceIssuerReference", "ISSUER-1"),
            new XElement(ram + "InvoicerTradeParty", new XElement(ram + "Name", "Invoicer")),
            new XElement(ram + "InvoiceeTradeParty", new XElement(ram + "Name", "Invoicee")),
            new XElement(ram + "PayerTradeParty", new XElement(ram + "Name", "Payer")),
            new XElement(ram + "TaxApplicableTradeCurrencyExchange", new XElement(ram + "SourceCurrencyCode", "EUR"),
                new XElement(ram + "TargetCurrencyCode", "USD"), new XElement(ram + "ConversionRate", "1.1")));
        var settlementBytes = Encoding.UTF8.GetBytes(settlementSource.ToString(SaveOptions.DisableFormatting));
        var settlementContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(SHA256.HashData(settlementBytes)), new Dictionary<string, bool>())
        { AdditionalCiiSettlementFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = true } };
        var settlementUnit = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(settlementBytes, settlementContext).Single();
        var settlementOutput = XDocument.Parse(Encoding.UTF8.GetString(settlementUnit.Xml)).Descendants(ram + "ApplicableHeaderTradeSettlement").Single();
        var settlementNames = new[] { "InvoiceIssuerReference", "InvoicerTradeParty", "InvoiceeTradeParty", "PayerTradeParty", "TaxApplicableTradeCurrencyExchange" };
        check(settlementNames.All(name => XNode.DeepEquals(headerSettlement.Element(ram + name), settlementOutput.Element(ram + name))) &&
            settlementOutput.Elements().Where(e => settlementNames.Contains(e.Name.LocalName)).Select(e => e.Name.LocalName).SequenceEqual(settlementNames),
            "Grouped CII unit retains allocated settlement fields in schema order");
        check(!FrenchGroupedMappingResultBuilder15.CreateUnits(settlementBytes).Complete,
            "Grouped CII settlement fields require allocation");
        var excludedSettlement = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(settlementBytes, settlementContext with
        { AdditionalCiiSettlementFieldsByInvoice = new Dictionary<string, bool> { ["INV-1"] = false } }).Single();
        check(!XDocument.Parse(Encoding.UTF8.GetString(excludedSettlement.Xml)).Descendants(ram + "InvoiceIssuerReference").Any(),
            "Grouped CII settlement allocation can exclude the fields");
        var additionalLineSource = new XDocument(source);
        var additionalLineAgreement = additionalLineSource.Descendants(ram + "IncludedSupplyChainTradeLineItem")
            .Single(item => (string?)item.Element(ram + "AssociatedDocumentLineDocument")?.Element(ram + "LineID") == "2")
            .Element(ram + "SpecifiedLineTradeAgreement")!;
        additionalLineAgreement.Add(new XElement(ram + "UltimateCustomerOrderReferencedDocument", new XElement(ram + "IssuerAssignedID", "ORDER-1")),
            new XElement(ram + "EffectiveNetProductTradePrice", new XElement(ram + "ChargeAmount", "75")));
        var additionalLineBytes = Encoding.UTF8.GetBytes(additionalLineSource.ToString(SaveOptions.DisableFormatting));
        var additionalLineUnit = FrenchGroupedUnitInvoiceBuilder15.Create(additionalLineBytes).Single();
        var additionalLineOutput = XDocument.Parse(Encoding.UTF8.GetString(additionalLineUnit.Xml)).Descendants(ram + "SpecifiedLineTradeAgreement").Single();
        check(XNode.DeepEquals(additionalLineAgreement.Element(ram + "UltimateCustomerOrderReferencedDocument"), additionalLineOutput.Element(ram + "UltimateCustomerOrderReferencedDocument")) &&
            XNode.DeepEquals(additionalLineAgreement.Element(ram + "EffectiveNetProductTradePrice"), additionalLineOutput.Element(ram + "EffectiveNetProductTradePrice")) &&
            additionalLineOutput.Elements().Last().Name == ram + "EffectiveNetProductTradePrice",
            "Grouped CII detail retains ultimate customer reference and effective net price");
        var headerPeriodSource = new XDocument(source);
        var periodSettlement = headerPeriodSource.Descendants(ram + "ApplicableHeaderTradeSettlement").Single();
        periodSettlement.Elements(ram + "BillingSpecifiedPeriod").Remove();
        periodSettlement.Element(ram + "SpecifiedTradeSettlementHeaderMonetarySummation")!.AddBeforeSelf(
            new XElement(ram + "BillingSpecifiedPeriod", new XElement(ram + "Description", "Service period")));
        var headerPeriodBytes = Encoding.UTF8.GetBytes(headerPeriodSource.ToString(SaveOptions.DisableFormatting));
        var headerPeriodContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(SHA256.HashData(headerPeriodBytes)), new Dictionary<string, bool>())
        { CiiBillingPeriodByInvoice = new Dictionary<string, bool> { ["INV-1"] = true } };
        var includedPeriod = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(headerPeriodBytes, headerPeriodContext).Single();
        var includedPeriodXml = XDocument.Parse(Encoding.UTF8.GetString(includedPeriod.Xml)).Descendants(ram + "ApplicableHeaderTradeSettlement").Single();
        var excludedPeriod = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(headerPeriodBytes, headerPeriodContext with
        { CiiBillingPeriodByInvoice = new Dictionary<string, bool> { ["INV-1"] = false } }).Single();
        check(XNode.DeepEquals(periodSettlement.Element(ram + "BillingSpecifiedPeriod"), includedPeriodXml.Element(ram + "BillingSpecifiedPeriod")) &&
            !XDocument.Parse(Encoding.UTF8.GetString(excludedPeriod.Xml)).Descendants(ram + "ApplicableHeaderTradeSettlement").Single().Elements(ram + "BillingSpecifiedPeriod").Any() &&
            !FrenchGroupedMappingResultBuilder15.CreateUnits(headerPeriodBytes).Complete,
            "Grouped CII header period retains complete allocated content or is excluded");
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
        var headerSource = new XDocument(source);
        headerSource.Root!.Element(rsm + "SupplyChainTradeTransaction")!.Element(ram + "ApplicableHeaderTradeSettlement")!
            .Add(new XElement(ram + "InvoiceReferencedDocument", new XElement(ram + "IssuerAssignedID", "OLD-CII")));
        var headerBytes = Encoding.UTF8.GetBytes(headerSource.ToString(SaveOptions.DisableFormatting));
        var headerHash = Convert.ToHexString(SHA256.HashData(headerBytes));
        var headerFacts = new FrenchGroupedHeaderReferenceContext15(headerHash, new Dictionary<string, bool> { ["INV-1"] = true });
        var headerReport = FrenchGroupedInvoiceReporting15.Create(headerBytes, context with { SourceSha256 = headerHash, HeaderReferences = headerFacts });
        var headerReportXml = headerReport.Documents.Count == 1 ? XDocument.Parse(Encoding.UTF8.GetString(headerReport.Documents[0].Document.Xml)) : null;
        var headerWithoutFacts = FrenchGroupedInvoiceReporting15.Create(headerBytes, context with { SourceSha256 = headerHash });
        check(headerReport.Complete && (string?)headerReportXml?.Descendants("Invoice").Single().Elements("ReferencedDocument").Single().Element("ID") == "OLD-CII" &&
            !headerWithoutFacts.Complete && headerWithoutFacts.Documents.Count == 0,
            "Raw grouped CII reporting retains an explicitly allocated header invoice reference");
        CheckInverseAllocation(check, source);
    }

    private static void CheckInverseAllocation(Action<bool, string> check, XDocument original)
    {
        XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var source = new XDocument(original);
        var root = source.Root!;
        root.Element(rsm + "ExchangedDocument")!.Element(ram + "TypeCode")!.Value = "389";
        root.Element(rsm + "ExchangedDocumentContext")!.Element(ram + "BusinessProcessSpecifiedDocumentContextParameter")!.Element(ram + "ID")!.Value = "B9";
        var transaction = root.Element(rsm + "SupplyChainTradeTransaction")!;
        var buyer = transaction.Element(ram + "ApplicableHeaderTradeAgreement")!.Element(ram + "BuyerTradeParty")!;
        buyer.Element(ram + "SpecifiedLegalOrganization")!.Add(new XElement(ram + "ID", new XAttribute("schemeID", "0002"), "987654321"));
        var sourceLines = transaction.Elements(ram + "IncludedSupplyChainTradeLineItem").ToArray();
        var group = new XElement(sourceLines[0]);
        var detail = new XElement(sourceLines[1]);
        foreach (var (line, lineId) in new[] { (group, "3"), (detail, "4") })
        {
            var document = line.Element(ram + "AssociatedDocumentLineDocument")!;
            document.Element(ram + "LineID")!.Value = lineId;
            if (document.Element(ram + "ParentLineID") is { } parent) parent.Value = "3";
            var lineAgreement = line.Element(ram + "SpecifiedLineTradeAgreement")!;
            lineAgreement.Element(ram + "ItemSellerTradeParty")!.ReplaceWith(new XElement(ram + "ItemSellerTradeParty", buyer.Attributes(), buyer.Nodes()));
            lineAgreement.Element(ram + "NetPriceProductTradePrice")!.Element(ram + "ChargeAmount")!.Value = "-100";
            var settlement = line.Element(ram + "SpecifiedLineTradeSettlement")!;
            var totals = settlement.Element(ram + "SpecifiedTradeSettlementLineMonetarySummation")!;
            totals.Element(ram + "LineTotalAmount")!.Value = "-100";
            if (totals.Element(ram + "GrandTotalAmount") is { } gross) gross.Value = "-100";
            settlement.Elements(ram + "AdditionalReferencedDocument").Single(reference => (string?)reference.Element(ram + "ReferenceTypeCode") == "AFL")
                .Element(ram + "IssuerAssignedID")!.Value = "INV-2";
        }
        var price = detail.Element(ram + "SpecifiedLineTradeAgreement")!.Element(ram + "NetPriceProductTradePrice")!;
        price.Parent!.AddFirst(new XElement(ram + "BuyerReference", "LINE-BUYER"));
        price.AddBeforeSelf(new XElement(ram + "BuyerOrderReferencedDocument", new XElement(ram + "IssuerAssignedID", "ORDER-4")));
        detail.Element(ram + "SpecifiedLineTradeSettlement")!.Add(new XElement(ram + "PayableSpecifiedTradeAccountingAccount", new XElement(ram + "ID", "PAYABLE-4")),
            new XElement(ram + "ReceivableSpecifiedTradeAccountingAccount", new XElement(ram + "ID", "ACCOUNT-4")));
        sourceLines[1].AddAfterSelf(group, detail);
        var tax = transaction.Element(ram + "ApplicableHeaderTradeSettlement")!.Element(ram + "ApplicableTradeTax")!;
        var inverseTax = new XElement(tax);
        inverseTax.Element(ram + "ExemptionReason")!.Value = "#INV-2#";
        inverseTax.Element(ram + "BasisAmount")!.Value = "-100";
        tax.AddAfterSelf(inverseTax);
        var bytes = Encoding.UTF8.GetBytes(source.ToString(SaveOptions.DisableFormatting));
        var context = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(SHA256.HashData(bytes)), new Dictionary<string, bool>())
        {
            InverseLineFieldsByInvoice = new Dictionary<string, IReadOnlyDictionary<string, bool>> { ["INV-2"] = new Dictionary<string, bool> { ["4"] = true } },
            InverseHeaderFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = true }
        };
        var missingRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bytes, context with { InverseLineFieldsByInvoice = null }); }
        catch (InvalidDataException) { missingRejected = true; }
        var units = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(bytes, context);
        var inverse = XDocument.Parse(Encoding.UTF8.GetString(units.Single(unit => unit.InvoiceId == "INV-2").Xml));
        var line4 = inverse.Descendants(ram + "IncludedSupplyChainTradeLineItem").Single();
        check(missingRejected && (string?)line4.Descendants(ram + "BuyerOrderReferencedDocument").Single().Element(ram + "IssuerAssignedID") == "ORDER-4" &&
            (string?)line4.Descendants(ram + "ReceivableSpecifiedTradeAccountingAccount").Single().Element(ram + "ID") == "ACCOUNT-4",
            "CII inverse unit allocations retain source line order and accounting references");
        var deliverySource = new XDocument(source);
        var deliveryLine = deliverySource.Descendants(ram + "IncludedSupplyChainTradeLineItem")
            .Single(item => (string?)item.Element(ram + "AssociatedDocumentLineDocument")?.Element(ram + "LineID") == "4");
        var lineDelivery = deliveryLine.Element(ram + "SpecifiedLineTradeDelivery")!;
        lineDelivery.Add(new XElement(ram + "ShipToTradeParty", new XElement(ram + "Name", "Recipient")),
            new XElement(ram + "UltimateShipToTradeParty", new XElement(ram + "Name", "Final recipient")),
            new XElement(ram + "DespatchAdviceReferencedDocument", new XElement(ram + "IssuerAssignedID", "DESPATCH-4")),
            new XElement(ram + "ReceivingAdviceReferencedDocument", new XElement(ram + "IssuerAssignedID", "RECEIPT-4")),
            new XElement(ram + "DeliveryNoteReferencedDocument", new XElement(ram + "IssuerAssignedID", "DELIVERY-4")));
        var deliveryBytes = Encoding.UTF8.GetBytes(deliverySource.ToString(SaveOptions.DisableFormatting));
        var deliveryContext = context with { InputSha256 = Convert.ToHexString(SHA256.HashData(deliveryBytes)) };
        var includedDelivery = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(deliveryBytes, deliveryContext).Single(unit => unit.InvoiceId == "INV-2");
        var excludedDelivery = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(deliveryBytes, deliveryContext with
        { InverseLineFieldsByInvoice = new Dictionary<string, IReadOnlyDictionary<string, bool>> { ["INV-2"] = new Dictionary<string, bool> { ["4"] = false } } }).Single(unit => unit.InvoiceId == "INV-2");
        var includedDeliveryXml = XDocument.Parse(Encoding.UTF8.GetString(includedDelivery.Xml)).Descendants(ram + "SpecifiedLineTradeDelivery").Single();
        var excludedDeliveryXml = XDocument.Parse(Encoding.UTF8.GetString(excludedDelivery.Xml)).Descendants(ram + "SpecifiedLineTradeDelivery").Single();
        check(XNode.DeepEquals(lineDelivery, includedDeliveryXml) && !excludedDeliveryXml.Elements(ram + "ShipToTradeParty").Any() &&
            !excludedDeliveryXml.Elements(ram + "DeliveryNoteReferencedDocument").Any() &&
            XNode.DeepEquals(lineDelivery.Element(ram + "BilledQuantity"), excludedDeliveryXml.Element(ram + "BilledQuantity")),
            "CII inverse delivery allocation preserves or excludes party fields without changing quantity");
        var withPayment = new XDocument(source);
        var invoiceTransaction = withPayment.Root!.Element(rsm + "SupplyChainTradeTransaction")!;
        invoiceTransaction.Element(ram + "ApplicableHeaderTradeAgreement")!.AddFirst(new XElement(ram + "BuyerReference", "BUYER-REF"));
        invoiceTransaction.Element(ram + "ApplicableHeaderTradeSettlement")!.Element(ram + "SpecifiedTradeSettlementHeaderMonetarySummation")!
            .AddBeforeSelf(new XElement(ram + "SpecifiedTradePaymentTerms", new XElement(ram + "Description", "Pay promptly")));
        var paymentBytes = Encoding.UTF8.GetBytes(withPayment.ToString(SaveOptions.DisableFormatting));
        var paymentContext = context with
        {
            InputSha256 = Convert.ToHexString(SHA256.HashData(paymentBytes)),
            InversePaymentFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = true }
        };
        var missingPaymentRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(paymentBytes, paymentContext with { InversePaymentFieldsByInvoice = null }); }
        catch (InvalidDataException) { missingPaymentRejected = true; }
        var allocated = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(paymentBytes, paymentContext);
        var output = XDocument.Parse(Encoding.UTF8.GetString(allocated.Single(unit => unit.InvoiceId == "INV-2").Xml));
        var excluded = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(paymentBytes, paymentContext with
        {
            InverseHeaderFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = false },
            InversePaymentFieldsByInvoice = new Dictionary<string, bool> { ["INV-2"] = false }
        });
        var excludedOutput = XDocument.Parse(Encoding.UTF8.GetString(excluded.Single(unit => unit.InvoiceId == "INV-2").Xml));
        check(missingPaymentRejected && (string?)output.Descendants(ram + "ApplicableHeaderTradeAgreement").Single().Element(ram + "BuyerReference") == "BUYER-REF" &&
            (string?)output.Descendants(ram + "SpecifiedTradePaymentTerms").Single().Element(ram + "Description") == "Pay promptly" &&
            excludedOutput.Descendants(ram + "ApplicableHeaderTradeAgreement").Single().Element(ram + "BuyerReference") is null && !excludedOutput.Descendants(ram + "SpecifiedTradePaymentTerms").Any() &&
            !excludedOutput.Descendants(ram + "IncludedNote").Any(),
            "CII inverse header and payment fields require separate source-bound decisions");
        var decisions = new FrenchGroupedInverseFieldFact15[]
        {
            new("header", null, "IncludedNote", 0, false), new("header", null, "BuyerReference", 0, true),
            new("payment", null, "SpecifiedTradePaymentTerms", 0, true),
            new("line", "4", "BuyerReference", 0, true),
            new("line", "4", "BuyerOrderReferencedDocument", 0, true),
            new("line", "4", "PayableSpecifiedTradeAccountingAccount", 0, false),
            new("line", "4", "ReceivableSpecifiedTradeAccountingAccount", 0, false)
        };
        var detailedContext = new FrenchGroupedHeaderReferenceContext15(Convert.ToHexString(SHA256.HashData(paymentBytes)), new Dictionary<string, bool>())
        { InverseFieldFactsByInvoice = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>> { ["INV-2"] = decisions } };
        var detailed = FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(paymentBytes, detailedContext);
        var detailedXml = XDocument.Parse(Encoding.UTF8.GetString(detailed.Single(unit => unit.InvoiceId == "INV-2").Xml));
        var unknownRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(paymentBytes, detailedContext with
            { InverseFieldFactsByInvoice = new Dictionary<string, IReadOnlyList<FrenchGroupedInverseFieldFact15>>
                { ["INV-2"] = decisions.Append(new FrenchGroupedInverseFieldFact15("line", "4", "Unknown", 0, true)).ToArray() } }); }
        catch (InvalidDataException) { unknownRejected = true; }
        var unsupported = new XDocument(withPayment);
        var unsupportedLine = unsupported.Descendants(ram + "IncludedSupplyChainTradeLineItem")
            .Single(line => (string?)line.Element(ram + "AssociatedDocumentLineDocument")?.Element(ram + "LineID") == "4");
        unsupportedLine.Element(ram + "SpecifiedLineTradeAgreement")!.Element(ram + "ItemSellerTradeParty")!
            .AddBeforeSelf(new XElement(ram + "RequisitionerReferencedDocument", new XElement(ram + "IssuerAssignedID", "OTHER")));
        var unsupportedBytes = Encoding.UTF8.GetBytes(unsupported.ToString(SaveOptions.DisableFormatting));
        var unsupportedRejected = false;
        try { FrenchGroupedUnitInvoiceBuilder15.CreateWithHeaderReferenceContext(unsupportedBytes,
            detailedContext with { InputSha256 = Convert.ToHexString(SHA256.HashData(unsupportedBytes)) }); }
        catch (InvalidDataException) { unsupportedRejected = true; }
        check(!detailedXml.Descendants(ram + "IncludedNote").Any() && (string?)detailedXml.Descendants(ram + "ApplicableHeaderTradeAgreement").Single().Element(ram + "BuyerReference") == "BUYER-REF" &&
            detailedXml.Descendants(ram + "SpecifiedTradePaymentTerms").Any() && detailedXml.Descendants(ram + "BuyerOrderReferencedDocument").Any() &&
            (string?)detailedXml.Descendants(ram + "SpecifiedLineTradeAgreement").Single().Element(ram + "BuyerReference") == "LINE-BUYER" &&
            !detailedXml.Descendants(ram + "PayableSpecifiedTradeAccountingAccount").Any() &&
            !detailedXml.Descendants(ram + "ReceivableSpecifiedTradeAccountingAccount").Any() && unknownRejected && unsupportedRejected,
            "Fine-grained CII inverse allocation preserves only selected fields and rejects unknown occurrences");
    }
}
