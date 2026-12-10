using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static XElement? CiiTaxRepresentative(InvoiceTaxRepresentative? representative)
    {
        if (representative is null)
            return null;
        var node = new XElement(Ram + "SellerTaxRepresentativeTradeParty");
        Add(node, Ram + "Name", representative.Name);
        if (representative.Address is not null)
            node.Add(CiiAddress(representative.Address));
        if (representative.VatId is not null)
            node.Add(new XElement(Ram + "SpecifiedTaxRegistration", new XElement(Ram + "ID", new XAttribute("schemeID", "VA"), representative.VatId)));
        return node;
    }

    private static XElement CiiAddress(InvoicePostalAddress address)
    {
        var node = new XElement(Ram + "PostalTradeAddress");
        Add(node, Ram + "PostcodeCode", address.PostalCode);
        Add(node, Ram + "LineOne", address.Street);
        Add(node, Ram + "LineTwo", address.AdditionalStreet);
        Add(node, Ram + "LineThree", address.ThirdAddressLine);
        Add(node, Ram + "CityName", address.City);
        Add(node, Ram + "CountryID", address.CountryCode);
        Add(node, Ram + "CountrySubDivisionName", address.Region);
        return node;
    }

    private static XElement? CiiDelivery(InvoiceDelivery? delivery)
    {
        if (delivery is null)
            return null;
        var node = new XElement(Ram + "ShipToTradeParty");
        if (delivery.LocationId is not null)
        {
            var id = new XElement(Ram + (delivery.LocationScheme is null ? "ID" : "GlobalID"), delivery.LocationId);
            if (delivery.LocationScheme is not null)
                id.SetAttributeValue("schemeID", delivery.LocationScheme);
            node.Add(id);
        }
        Add(node, Ram + "Name", delivery.Name);
        if (delivery.Address is not null)
            node.Add(CiiAddress(delivery.Address));
        return node;
    }

    private static XElement? CiiPayee(InvoicePayee? payee)
    {
        if (payee is null)
            return null;
        var party = new XElement(Ram + "PayeeTradeParty");
        if (payee.Id is not null)
        {
            var id = new XElement(Ram + (payee.IdScheme is null ? "ID" : "GlobalID"), payee.Id);
            if (payee.IdScheme is not null)
                id.SetAttributeValue("schemeID", payee.IdScheme);
            party.Add(id);
        }
        Add(party, Ram + "Name", payee.Name);
        if (payee.LegalRegistrationId is not null)
        {
            var id = new XElement(Ram + "ID", payee.LegalRegistrationId);
            if (payee.LegalRegistrationScheme is not null)
                id.SetAttributeValue("schemeID", payee.LegalRegistrationScheme);
            party.Add(new XElement(Ram + "SpecifiedLegalOrganization", id));
        }
        return party;
    }

    private static XElement CiiAdditionalPayment(InvoiceAdditionalPayment entry)
    {
        var node = new XElement(Ram + "SpecifiedTradeSettlementPaymentMeans");
        if (entry.PaymentReference is not null || entry.MandateId is not null)
            throw new ArgumentException("Additional payment reference or mandate has no separate CII mapping.");
        Add(node, Ram + "TypeCode", entry.Payment?.MeansCode);
        Add(node, Ram + "Information", entry.Information);
        if (entry.Card is { } card)
        {
            var cardNode = new XElement(Ram + "ApplicableTradeSettlementFinancialCard");
            Add(cardNode, Ram + "ID", card.PrimaryAccountNumber);
            Add(cardNode, Ram + "CardholderName", card.HolderName);
            node.Add(cardNode);
        }
        if (entry.DebitedAccountId is not null)
            node.Add(new XElement(Ram + "PayerPartyDebtorFinancialAccount", new XElement(Ram + (entry.DebitedAccountIsProprietary ? "ProprietaryID" : "IBANID"), entry.DebitedAccountId)));
        if (entry.Payment?.AccountId is not null || entry.AccountName is not null)
        {
            var account = new XElement(Ram + "PayeePartyCreditorFinancialAccount");
            if (!entry.AccountIsProprietary)
                Add(account, Ram + "IBANID", entry.Payment?.AccountId);
            Add(account, Ram + "AccountName", entry.AccountName);
            if (entry.AccountIsProprietary)
                Add(account, Ram + "ProprietaryID", entry.Payment?.AccountId);
            node.Add(account);
        }
        if (entry.Payment?.FinancialInstitutionId is { } institution)
            node.Add(new XElement(Ram + "PayeeSpecifiedCreditorFinancialInstitution", new XElement(Ram + "BICID", institution)));
        return node;
    }

    private static XElement CiiNote(string content, string? subject)
    {
        var parsed = DecodeUblNote(content);
        if (subject is not null && parsed.Subject is not null && parsed.Subject != subject)
            throw new ArgumentException("The note prefix conflicts with its subject code.");
        var text = subject is not null && parsed.Subject == subject ? parsed.Content : content;
        return new XElement(Ram + "IncludedNote", new XElement(Ram + "Content", text), subject is null ? null : new XElement(Ram + "SubjectCode", subject));
    }

    private static XElement WriteCii(InvoiceDocument d)
    {
        var root = new XElement(Rsm + "CrossIndustryInvoice", new XAttribute(XNamespace.Xmlns + "ram", Ram), new XAttribute(XNamespace.Xmlns + "udt", Udt), new XAttribute(XNamespace.Xmlns + "qdt", Qdt));
        root.Add(new XElement(Rsm + "ExchangedDocumentContext",
            d.IsTest is null ? null : new XElement(Ram + "TestIndicator", new XElement(Udt + "Indicator", XmlConvert.ToString(d.IsTest.Value))),
            d.ProcessId is null ? null : new XElement(Ram + "BusinessProcessSpecifiedDocumentContextParameter", new XElement(Ram + "ID", d.ProcessId)),
            new XElement(Ram + "GuidelineSpecifiedDocumentContextParameter", new XElement(Ram + "ID", d.CustomizationId ?? ""))));
        root.Add(new XElement(Rsm + "ExchangedDocument", new XElement(Ram + "ID", d.Id ?? ""),
            d.TypeCode is null ? null : new XElement(Ram + "TypeCode", d.TypeCode),
            d.IssueDate is null ? null : new XElement(Ram + "IssueDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.IssueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))),
            d.IsCopy is null ? null : new XElement(Ram + "CopyIndicator", new XElement(Udt + "Indicator", XmlConvert.ToString(d.IsCopy.Value))),
            d.Note is null ? null : CiiNote(d.Note, d.NoteSubjectCode),
            d.AdditionalNotes.Select((note, i) => CiiNote(note, d.AdditionalNoteSubjectCodes.Count == 0 ? null : d.AdditionalNoteSubjectCodes[i]))));
        var agreement = new XElement(Ram + "ApplicableHeaderTradeAgreement");
        Add(agreement, Ram + "BuyerReference", d.BuyerReference);
        agreement.Add(CiiParty("SellerTradeParty", d.Seller), CiiParty("BuyerTradeParty", d.Buyer));
        agreement.Add(CiiTaxRepresentative(d.TaxRepresentative));
        if (d.SalesOrderReference is not null)
            agreement.Add(new XElement(Ram + "SellerOrderReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.SalesOrderReference)));
        if (d.PurchaseOrderReference is not null)
            agreement.Add(new XElement(Ram + "BuyerOrderReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.PurchaseOrderReference)));
        if (d.ContractReference is not null)
            agreement.Add(new XElement(Ram + "ContractReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.ContractReference)));
        foreach (var document in d.SupportingDocuments)
        {
            var reference = new XElement(Ram + "AdditionalReferencedDocument");
            Add(reference, Ram + "IssuerAssignedID", document.Id);
            Add(reference, Ram + "URIID", document.Uri);
            Add(reference, Ram + "TypeCode", "916");
            Add(reference, Ram + "Name", document.Description);
            if (document.Content is not null)
                reference.Add(new XElement(Ram + "AttachmentBinaryObject", new XAttribute("mimeCode", document.MimeType!), new XAttribute("filename", document.FileName!), Convert.ToBase64String(document.Content)));
            agreement.Add(reference);
        }
        if (d.TenderReference is not null)
            agreement.Add(new XElement(Ram + "AdditionalReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.TenderReference), new XElement(Ram + "TypeCode", "50")));
        if (d.InvoicedObjectId is not null)
        {
            var reference = new XElement(Ram + "AdditionalReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.InvoicedObjectId), new XElement(Ram + "TypeCode", "130"));
            Add(reference, Ram + "ReferenceTypeCode", d.InvoicedObjectScheme);
            agreement.Add(reference);
        }
        if (d.ProjectReference is not null || d.ProjectName is not null)
        {
            var project = new XElement(Ram + "SpecifiedProcuringProject");
            Add(project, Ram + "ID", d.ProjectReference);
            Add(project, Ram + "Name", d.ProjectName);
            agreement.Add(project);
        }
        var lines = d.Lines.Select(CiiLine).ToArray();
        var settlement = new XElement(Ram + "ApplicableHeaderTradeSettlement");
        Add(settlement, Ram + "CreditorReferenceID", d.CreditorIdentifier);
        Add(settlement, Ram + "PaymentReference", d.PaymentReference);
        Add(settlement, Ram + "TaxCurrencyCode", d.TaxAccountingCurrencyCode);
        Add(settlement, Ram + "InvoiceCurrencyCode", d.CurrencyCode);
        settlement.Add(CiiPayee(d.Payee));
        if (d.Payment is not null || d.PaymentAccountName is not null || d.PaymentMeansText is not null || d.PaymentCard is not null || d.DirectDebit?.DebitedAccountId is not null)
        {
            var payment = new XElement(Ram + "SpecifiedTradeSettlementPaymentMeans");
            Add(payment, Ram + "TypeCode", d.Payment?.MeansCode);
            Add(payment, Ram + "Information", d.PaymentMeansText);
            if (d.PaymentCard is { } card)
            {
                var cardNode = new XElement(Ram + "ApplicableTradeSettlementFinancialCard");
                Add(cardNode, Ram + "ID", card.PrimaryAccountNumber);
                Add(cardNode, Ram + "CardholderName", card.HolderName);
                payment.Add(cardNode);
            }
            if (d.DirectDebit?.DebitedAccountId is { } debtorAccount)
                payment.Add(new XElement(Ram + "PayerPartyDebtorFinancialAccount", new XElement(Ram + (d.DirectDebit?.AccountIsProprietary == true ? "ProprietaryID" : "IBANID"), debtorAccount)));
            if (d.Payment?.AccountId is not null || d.PaymentAccountName is not null)
            {
                var account = new XElement(Ram + "PayeePartyCreditorFinancialAccount");
                if (!d.PaymentAccountIsProprietary)
                    Add(account, Ram + "IBANID", d.Payment?.AccountId);
                Add(account, Ram + "AccountName", d.PaymentAccountName);
                if (d.PaymentAccountIsProprietary)
                    Add(account, Ram + "ProprietaryID", d.Payment?.AccountId);
                payment.Add(account);
            }
            if (d.Payment?.FinancialInstitutionId is { } institutionId)
                payment.Add(new XElement(Ram + "PayeeSpecifiedCreditorFinancialInstitution", new XElement(Ram + "BICID", institutionId)));
            settlement.Add(payment);
        }
        foreach (var additionalPayment in d.AdditionalPayments)
            settlement.Add(CiiAdditionalPayment(additionalPayment));
        foreach (var t in d.TaxSubtotals)
        {
            var tax = new XElement(Ram + "ApplicableTradeTax");
            AddCiiAmount(tax, "CalculatedAmount", t.TaxAmount, d.CurrencyCode);
            Add(tax, Ram + "TypeCode", t.TaxSchemeCode);
            Add(tax, Ram + "ExemptionReason", t.ExemptionReason);
            AddCiiAmount(tax, "BasisAmount", t.TaxableAmount, d.CurrencyCode);
            Add(tax, Ram + "CategoryCode", t.CategoryCode);
            Add(tax, Ram + "ExemptionReasonCode", t.ExemptionReasonCode);
            var taxPointDate = t.HasIndividualTaxPoint ? t.TaxPointDate : d.TaxPointDate;
            var taxPointCode = t.HasIndividualTaxPoint ? t.TaxPointDateCode : d.TaxPointDateCode;
            if (taxPointDate is not null)
                tax.Add(new XElement(Ram + "TaxPointDate", new XElement(Udt + "DateString", new XAttribute("format", "102"), taxPointDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            Add(tax, Ram + "DueDateTypeCode", UblTaxPointCode(taxPointCode));
            Add(tax, Ram + "RateApplicablePercent", Format(t.Percent));
            settlement.Add(tax);
        }
        if (d.PeriodStart is not null || d.PeriodEnd is not null)
        {
            var period = new XElement(Ram + "BillingSpecifiedPeriod");
            if (d.PeriodStart is not null)
                period.Add(new XElement(Ram + "StartDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.PeriodStart.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            if (d.PeriodEnd is not null)
                period.Add(new XElement(Ram + "EndDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.PeriodEnd.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(period);
        }
        foreach (var adjustment in d.Adjustments)
            settlement.Add(CiiAdjustment(adjustment));
        if (d.DueDate is not null || d.PaymentTerms is not null || d.DirectDebit?.MandateId is not null)
        {
            var terms = new XElement(Ram + "SpecifiedTradePaymentTerms");
            Add(terms, Ram + "Description", d.PaymentTerms);
            if (d.DueDate is not null)
                terms.Add(new XElement(Ram + "DueDateDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.DueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            Add(terms, Ram + "DirectDebitMandateID", d.DirectDebit?.MandateId);
            settlement.Add(terms);
        }
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var sums = new XElement(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation");
            AddCiiAmount(sums, "LineTotalAmount", t.LineExtensionAmount, d.CurrencyCode);
            AddCiiAmount(sums, "ChargeTotalAmount", t.ChargeTotalAmount, d.CurrencyCode);
            AddCiiAmount(sums, "AllowanceTotalAmount", t.AllowanceTotalAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxBasisTotalAmount", t.TaxExclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxTotalAmount", t.TaxAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxTotalAmount", d.TaxAccountingAmount, d.TaxAccountingCurrencyCode);
            AddCiiAmount(sums, "RoundingAmount", t.PayableRoundingAmount, d.CurrencyCode);
            AddCiiAmount(sums, "GrandTotalAmount", t.TaxInclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TotalPrepaidAmount", t.PrepaidAmount, d.CurrencyCode);
            AddCiiAmount(sums, "DuePayableAmount", t.PayableAmount, d.CurrencyCode);
            settlement.Add(sums);
        }
        if (d.ReferencedInvoiceId is not null || d.ReferencedInvoiceDate is not null)
        {
            var reference = new XElement(Ram + "InvoiceReferencedDocument");
            Add(reference, Ram + "IssuerAssignedID", d.ReferencedInvoiceId);
            if (d.ReferencedInvoiceDate is not null)
                reference.Add(new XElement(Ram + "FormattedIssueDateTime", new XElement(Qdt + "DateTimeString", new XAttribute("format", "102"), d.ReferencedInvoiceDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(reference);
        }
        foreach (var preceding in d.AdditionalInvoiceReferences)
        {
            var reference = new XElement(Ram + "InvoiceReferencedDocument");
            Add(reference, Ram + "IssuerAssignedID", preceding.Id);
            if (preceding.IssueDate is not null)
                reference.Add(new XElement(Ram + "FormattedIssueDateTime", new XElement(Qdt + "DateTimeString", new XAttribute("format", "102"), preceding.IssueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(reference);
        }
        if (d.BuyerAccountingReference is not null)
            settlement.Add(new XElement(Ram + "ReceivableSpecifiedTradeAccountingAccount", new XElement(Ram + "ID", d.BuyerAccountingReference)));
        var headerDelivery = new XElement(Ram + "ApplicableHeaderTradeDelivery");
        headerDelivery.Add(CiiDelivery(d.Delivery));
        if (d.DeliveryDate is not null)
            headerDelivery.Add(new XElement(Ram + "ActualDeliverySupplyChainEvent", new XElement(Ram + "OccurrenceDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), d.DeliveryDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)))));
        if (d.DespatchAdviceReference is not null)
            headerDelivery.Add(new XElement(Ram + "DespatchAdviceReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.DespatchAdviceReference)));
        if (d.ReceivingAdviceReference is not null)
            headerDelivery.Add(new XElement(Ram + "ReceivingAdviceReferencedDocument", new XElement(Ram + "IssuerAssignedID", d.ReceivingAdviceReference)));
        root.Add(new XElement(Rsm + "SupplyChainTradeTransaction", lines, agreement, headerDelivery, settlement));
        return root;
    }

    private static XElement CiiAdjustment(InvoiceAdjustment adjustment)
    {
        var node = new XElement(Ram + "SpecifiedTradeAllowanceCharge");
        if (adjustment.IsCharge is not null)
            node.Add(new XElement(Ram + "ChargeIndicator", new XElement(Udt + "Indicator", XmlConvert.ToString(adjustment.IsCharge.Value))));
        Add(node, Ram + "CalculationPercent", Format(adjustment.Percent));
        AddCiiAmount(node, "BasisAmount", adjustment.BaseAmount, null);
        AddCiiAmount(node, "ActualAmount", adjustment.Amount, null);
        Add(node, Ram + "ReasonCode", adjustment.ReasonCode);
        Add(node, Ram + "Reason", adjustment.Reason);
        if (adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
        {
            var tax = new XElement(Ram + "CategoryTradeTax");
            Add(tax, Ram + "TypeCode", adjustment.TaxSchemeCode);
            Add(tax, Ram + "CategoryCode", adjustment.TaxCategoryCode);
            Add(tax, Ram + "RateApplicablePercent", Format(adjustment.TaxPercent));
            node.Add(tax);
        }
        return node;
    }

    private static XElement CiiLine(InvoiceLine line)
    {
        var delivery = new XElement(Ram + "SpecifiedLineTradeDelivery");
        if (line.Quantity is not null)
        {
            var quantity = new XElement(Ram + "BilledQuantity", Format(line.Quantity));
            if (line.UnitCode is not null)
                quantity.SetAttributeValue("unitCode", line.UnitCode);
            delivery.Add(quantity);
        }
        var settlement = new XElement(Ram + "SpecifiedLineTradeSettlement");
        var sums = new XElement(Ram + "SpecifiedTradeSettlementLineMonetarySummation");
        AddCiiAmount(sums, "LineTotalAmount", line.NetAmount, null);
        if (line.TaxCategoryCode is not null)
        {
            var tax = new XElement(Ram + "ApplicableTradeTax");
            Add(tax, Ram + "TypeCode", line.TaxSchemeCode);
            Add(tax, Ram + "CategoryCode", line.TaxCategoryCode);
            Add(tax, Ram + "RateApplicablePercent", Format(line.TaxPercent));
            settlement.Add(tax);
        }
        if (line.PeriodStart is not null || line.PeriodEnd is not null)
        {
            var period = new XElement(Ram + "BillingSpecifiedPeriod");
            if (line.PeriodStart is not null)
                period.Add(new XElement(Ram + "StartDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), line.PeriodStart.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            if (line.PeriodEnd is not null)
                period.Add(new XElement(Ram + "EndDateTime", new XElement(Udt + "DateTimeString", new XAttribute("format", "102"), line.PeriodEnd.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture))));
            settlement.Add(period);
        }
        if (line.Adjustments is not null)
            foreach (var adjustment in line.Adjustments)
                settlement.Add(CiiAdjustment(adjustment));
        settlement.Add(sums);
        if (line.InvoicedObjectId is not null)
        {
            var reference = new XElement(Ram + "AdditionalReferencedDocument", new XElement(Ram + "IssuerAssignedID", line.InvoicedObjectId), new XElement(Ram + "TypeCode", "130"));
            Add(reference, Ram + "ReferenceTypeCode", line.InvoicedObjectScheme);
            settlement.Add(reference);
        }
        if (line.BuyerAccountingReference is not null)
            settlement.Add(new XElement(Ram + "ReceivableSpecifiedTradeAccountingAccount", new XElement(Ram + "ID", line.BuyerAccountingReference)));
        var agreement = new XElement(Ram + "SpecifiedLineTradeAgreement", new XElement(Ram + "NetPriceProductTradePrice"));
        if (line.GrossUnitPrice is not null || line.PriceDiscountAmount is not null)
        {
            var gross = new XElement(Ram + "GrossPriceProductTradePrice");
            AddCiiAmount(gross, "ChargeAmount", line.GrossUnitPrice, null);
            var grossBasisQuantity = line.HasSeparateGrossPriceBase ? line.GrossPriceBaseQuantity : line.PriceBaseQuantity;
            var grossBasisUnit = line.HasSeparateGrossPriceBase ? line.GrossPriceBaseUnitCode : line.PriceBaseUnitCode;
            if (grossBasisQuantity is not null)
            {
                var basis = new XElement(Ram + "BasisQuantity", Format(grossBasisQuantity));
                if (grossBasisUnit is not null)
                    basis.SetAttributeValue("unitCode", grossBasisUnit);
                gross.Add(basis);
            }
            if (line.PriceDiscountAmount is not null)
                gross.Add(new XElement(Ram + "AppliedTradeAllowanceCharge", new XElement(Ram + "ChargeIndicator", new XElement(Udt + "Indicator", "false")), new XElement(Ram + "ActualAmount", Format(line.PriceDiscountAmount))));
            agreement.AddFirst(gross);
        }
        if (line.PurchaseOrderLineId is not null)
            agreement.AddFirst(new XElement(Ram + "BuyerOrderReferencedDocument", new XElement(Ram + "LineID", line.PurchaseOrderLineId)));
        AddCiiAmount(agreement.Element(Ram + "NetPriceProductTradePrice")!, "ChargeAmount", line.UnitPrice, null);
        if (line.PriceBaseQuantity is not null && !line.SuppressNetPriceBase)
        {
            var basis = new XElement(Ram + "BasisQuantity", Format(line.PriceBaseQuantity));
            if (line.PriceBaseUnitCode is not null)
                basis.SetAttributeValue("unitCode", line.PriceBaseUnitCode);
            agreement.Element(Ram + "NetPriceProductTradePrice")!.Add(basis);
        }
        var product = new XElement(Ram + "SpecifiedTradeProduct");
        if (line.StandardItemId is not null)
        {
            var id = new XElement(Ram + "GlobalID", line.StandardItemId);
            if (line.StandardItemScheme is not null)
                id.SetAttributeValue("schemeID", line.StandardItemScheme);
            product.Add(id);
        }
        Add(product, Ram + "SellerAssignedID", line.SellerItemId);
        Add(product, Ram + "BuyerAssignedID", line.BuyerItemId);
        Add(product, Ram + "Name", line.Description);
        Add(product, Ram + "Description", line.ItemDetail);
        foreach (var attribute in line.Attributes)
        {
            var property = new XElement(Ram + "ApplicableProductCharacteristic");
            Add(property, Ram + "Description", attribute.Name);
            Add(property, Ram + "Value", attribute.Value);
            product.Add(property);
        }
        if (line.Classifications is not null)
            foreach (var classification in line.Classifications)
            {
                var code = new XElement(Ram + "ClassCode", classification.Code ?? "");
                if (classification.Scheme is not null)
                    code.SetAttributeValue("listID", classification.Scheme);
                if (classification.SchemeVersion is not null)
                    code.SetAttributeValue("listVersionID", classification.SchemeVersion);
                product.Add(new XElement(Ram + "DesignatedProductClassification", code));
            }
        if (line.OriginCountryCode is not null)
            product.Add(new XElement(Ram + "OriginTradeCountry", new XElement(Ram + "ID", line.OriginCountryCode)));
        var documentLine = new XElement(Ram + "AssociatedDocumentLineDocument", new XElement(Ram + "LineID", line.Id ?? ""));
        if (line.LineNote is not null)
            documentLine.Add(new XElement(Ram + "IncludedNote", new XElement(Ram + "Content", line.LineNote)));
        return new XElement(Ram + "IncludedSupplyChainTradeLineItem", documentLine, product, agreement, delivery, settlement);
    }

    private static XElement? CiiParty(string name, InvoiceParty? party)
    {
        if (party is null)
            return null;
        var result = new XElement(Ram + name);
        Add(result, Ram + "ID", party.PartyLocalId);
        foreach (var extra in party.AdditionalIdentifiers.Where(x => x.Scheme is null))
            Add(result, Ram + "ID", extra.Value);
        if (party.PartyGlobalId is not null)
        {
            var id = new XElement(Ram + "GlobalID", party.PartyGlobalId);
            if (party.PartyGlobalScheme is not null)
                id.SetAttributeValue("schemeID", party.PartyGlobalScheme);
            result.Add(id);
        }
        foreach (var extra in party.AdditionalIdentifiers.Where(x => x.Scheme is not null))
            result.Add(new XElement(Ram + "GlobalID", new XAttribute("schemeID", extra.Scheme!), extra.Value));
        Add(result, Ram + "Name", party.Name);
        Add(result, Ram + "Description", party.LegalInformation);
        if (party.CompanyId is not null || party.TradingName is not null)
        {
            var organization = new XElement(Ram + "SpecifiedLegalOrganization");
            if (party.CompanyId is not null)
            {
                var companyId = new XElement(Ram + "ID", party.CompanyId);
                if (party.CompanyScheme is not null)
                    companyId.SetAttributeValue("schemeID", party.CompanyScheme);
                organization.Add(companyId);
            }
            Add(organization, Ram + "TradingBusinessName", party.TradingName);
            result.Add(organization);
        }
        if (party.ContactName is not null || party.ContactTelephone is not null || party.ContactEmail is not null)
        {
            var contact = new XElement(Ram + "DefinedTradeContact");
            Add(contact, Ram + "PersonName", party.ContactName);
            if (party.ContactTelephone is not null)
                contact.Add(new XElement(Ram + "TelephoneUniversalCommunication", new XElement(Ram + "CompleteNumber", party.ContactTelephone)));
            if (party.ContactEmail is not null)
                contact.Add(new XElement(Ram + "EmailURIUniversalCommunication", new XElement(Ram + "URIID", party.ContactEmail)));
            result.Add(contact);
        }
        if (HasAddress(party))
        {
            var address = new XElement(Ram + "PostalTradeAddress");
            Add(address, Ram + "PostcodeCode", party.PostalCode);
            Add(address, Ram + "LineOne", party.Street);
            Add(address, Ram + "LineTwo", party.AdditionalStreet);
            Add(address, Ram + "LineThree", party.ThirdAddressLine);
            Add(address, Ram + "CityName", party.City);
            Add(address, Ram + "CountryID", party.CountryCode);
            Add(address, Ram + "CountrySubDivisionName", party.Region);
            result.Add(address);
        }
        if (party.EndpointId is not null)
        {
            var uri = new XElement(Ram + "URIID", party.EndpointId);
            if (party.EndpointScheme is not null)
                uri.SetAttributeValue("schemeID", party.EndpointScheme);
            result.Add(new XElement(Ram + "URIUniversalCommunication", uri));
        }
        if (party.VatId is not null)
            result.Add(new XElement(Ram + "SpecifiedTaxRegistration", new XElement(Ram + "ID", new XAttribute("schemeID", "VA"), party.VatId)));
        if (party.TaxRegistrationId is not null)
            result.Add(new XElement(Ram + "SpecifiedTaxRegistration", new XElement(Ram + "ID", new XAttribute("schemeID", "FC"), party.TaxRegistrationId)));
        return result;
    }

    private static void ApplyCiiExtensions(XElement root, IReadOnlyList<InvoiceExtension> extensions)
    {
        if (extensions.Count > 10_000)
            throw new ArgumentException("CII extension count exceeds the limit.");
        if (extensions.Any(x => x is null || string.IsNullOrEmpty(x.SourcePath) || string.IsNullOrEmpty(x.ParentPath)))
            throw new ArgumentException("CII extension paths must be specified.");
        var count = 0;
        long characters = 0;
        var active = new HashSet<InvoiceExtensionNode>(ReferenceEqualityComparer.Instance);
        var sourceOrders = new Dictionary<XElement, IReadOnlyList<string>>();
        foreach (var extension in extensions.Where(x => x.Node is not null).OrderBy(x => x.ParentPath.Count(c => c == '/')).ThenBy(x => x.Position))
        {
            if (extension.Attribute is not null || extension.Position < 0)
                throw new ArgumentException("Invalid CII child extension at " + extension.SourcePath + ".");
            var parent = ResolveCiiExtensionParent(root, extension.ParentPath, extension.ParentSignature);
            if (extension.ParentElementOrder is not null)
            {
                if (sourceOrders.TryGetValue(parent, out var previous) && !previous.SequenceEqual(extension.ParentElementOrder))
                    throw new ArgumentException("Inconsistent CII extension sibling order: " + extension.SourcePath);
                sourceOrders[parent] = extension.ParentElementOrder;
            }
            var child = BuildNode(extension.Node!, 0);
            var siblings = parent.Elements().ToArray();
            if (extension.Position > siblings.Length)
                throw new ArgumentException("CII extension position is no longer available: " + extension.SourcePath);
            if (extension.Position == siblings.Length)
                parent.Add(child);
            else
                siblings[extension.Position].AddBeforeSelf(child);
        }
        foreach (var (parent, order) in sourceOrders)
        {
            var remaining = parent.Elements().ToList();
            var ordered = new List<XElement>(remaining.Count);
            foreach (var name in order)
            {
                var match = remaining.FindIndex(x => x.Name.ToString() == name);
                if (match < 0)
                    throw new ArgumentException("A CII extension sibling is missing: " + SourcePath(parent));
                ordered.Add(remaining[match]);
                remaining.RemoveAt(match);
            }
            if (remaining.Count != 0)
                throw new ArgumentException("Unexpected CII extension sibling: " + SourcePath(parent));
            foreach (var child in ordered)
                child.Remove();
            parent.Add(ordered);
        }
        foreach (var extension in extensions.Where(x => x.Attribute is not null))
        {
            if (extension.Node is not null || extension.Position != -1)
                throw new ArgumentException("Invalid CII attribute extension at " + extension.SourcePath + ".");
            var parent = ResolveCiiExtensionParent(root, extension.ParentPath, extension.ParentSignature);
            var attribute = extension.Attribute!;
            var name = ExtensionName(attribute.NamespaceUri, attribute.LocalName);
            if (parent.Attribute(name) is not null)
                throw new ArgumentException("CII extension attribute collides with a modeled attribute: " + extension.SourcePath);
            AddCharacters(attribute.Value);
            parent.Add(new XAttribute(name, attribute.Value));
        }
        if (extensions.Any(x => x.Node is null && x.Attribute is null))
            throw new ArgumentException("Empty CII extension entry.");

        XElement BuildNode(InvoiceExtensionNode node, int depth)
        {
            if (node.Attributes is null || node.Content is null)
                throw new ArgumentException("CII extension node collections must be specified.");
            if (++count > 100_000 || depth > 128 || !active.Add(node))
                throw new ArgumentException("CII extension structure exceeds limits or contains a cycle.");
            var result = new XElement(ExtensionName(node.NamespaceUri, node.LocalName));
            foreach (var attribute in node.Attributes)
            {
                if (attribute is null || attribute.Value is null)
                    throw new ArgumentException("Invalid CII extension attribute.");
                AddCharacters(attribute.Value);
                result.Add(new XAttribute(ExtensionName(attribute.NamespaceUri, attribute.LocalName), attribute.Value));
            }
            foreach (var content in node.Content)
            {
                if (content is null)
                    throw new ArgumentException("Invalid CII extension content.");
                if ((content.Text is null) == (content.Node is null))
                    throw new ArgumentException("CII extension content must contain exactly one text or element value.");
                if (content.Node is not null)
                    result.Add(BuildNode(content.Node, depth + 1));
                else
                {
                    AddCharacters(content.Text!);
                    result.Add(new XText(content.Text!));
                }
            }
            active.Remove(node);
            return result;
        }
        void AddCharacters(string value)
        {
            characters += value.Length;
            if (characters > MaxCharacters)
                throw new ArgumentException("CII extension character limit exceeded.");
        }
    }

    private static XName ExtensionName(string namespaceUri, string localName)
    {
        if (namespaceUri is null || localName is null || namespaceUri == "http://www.w3.org/2000/xmlns/" || localName == "xmlns")
            throw new ArgumentException("Invalid CII extension name.");
        XmlConvert.VerifyNCName(localName);
        return XName.Get(localName, namespaceUri);
    }

    private static XElement ResolveCiiExtensionParent(XElement root, string path, string? expectedSignature)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/')
            throw new ArgumentException("Invalid CII extension parent path.");
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments[0] != LossPathName(root.Name))
            throw new ArgumentException("CII extension parent root does not match.");
        XElement? current = root;
        var names = new List<string>();
        foreach (var segment in segments.Skip(1))
        {
            var name = segment;
            var index = 1;
            var bracket = segment.LastIndexOf('[');
            if (bracket >= 0)
            {
                if (!segment.EndsWith(']') || !int.TryParse(segment.AsSpan(bracket + 1, segment.Length - bracket - 2), out index) || index < 1)
                    throw new ArgumentException("Invalid CII extension parent index: " + path);
                name = segment[..bracket];
            }
            names.Add(name);
            current = current?.Elements().Where(x => LossPathName(x.Name) == name).Skip(index - 1).FirstOrDefault();
        }
        if (current is not null && (expectedSignature is null || string.Equals(expectedSignature, CiiAnchorSignature(current), StringComparison.Ordinal)))
            return current;
        if (!string.IsNullOrEmpty(expectedSignature))
        {
            var candidates = new List<XElement> { root };
            foreach (var name in names)
            {
                candidates = candidates.SelectMany(x => x.Elements().Where(y => LossPathName(y.Name) == name)).Take(10_001).ToList();
                if (candidates.Count > 10_000)
                    throw new ArgumentException("CII extension parent search exceeds the limit: " + path);
            }
            var matching = candidates.Where(x => string.Equals(expectedSignature, CiiAnchorSignature(x), StringComparison.Ordinal)).Take(2).ToArray();
            if (matching.Length == 1)
                return matching[0];
        }
        throw new ArgumentException("CII extension parent is missing or ambiguous: " + path);
    }

}
