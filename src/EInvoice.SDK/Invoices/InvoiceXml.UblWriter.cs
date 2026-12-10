using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public static partial class InvoiceXml
{
    private static void AddUblTaxRepresentative(XElement root, InvoiceTaxRepresentative? representative)
    {
        if (representative is null)
            return;
        var node = new XElement(Cac + "TaxRepresentativeParty");
        if (representative.Name is not null)
            node.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", representative.Name)));
        if (representative.Address is not null)
            node.Add(UblAddress("PostalAddress", representative.Address));
        if (representative.VatId is not null)
            node.Add(new XElement(Cac + "PartyTaxScheme", new XElement(Cbc + "CompanyID", representative.VatId), new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT"))));
        root.Add(node);
    }

    private static XElement UblAddress(string name, InvoicePostalAddress address)
    {
        var node = new XElement(Cac + name);
        Add(node, Cbc + "StreetName", address.Street);
        Add(node, Cbc + "AdditionalStreetName", address.AdditionalStreet);
        Add(node, Cbc + "CityName", address.City);
        Add(node, Cbc + "PostalZone", address.PostalCode);
        Add(node, Cbc + "CountrySubentity", address.Region);
        if (address.ThirdAddressLine is not null)
            node.Add(new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", address.ThirdAddressLine)));
        if (address.CountryCode is not null)
            node.Add(new XElement(Cac + "Country", new XElement(Cbc + "IdentificationCode", address.CountryCode)));
        return node;
    }

    private static void AddUblDelivery(XElement root, InvoiceDelivery? delivery, DateOnly? date)
    {
        if (delivery is null && date is null)
            return;
        var node = new XElement(Cac + "Delivery");
        Add(node, Cbc + "ActualDeliveryDate", date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (delivery is not null && (delivery.LocationId is not null || delivery.Address is not null))
        {
            var location = new XElement(Cac + "DeliveryLocation");
            if (delivery.LocationId is not null)
            {
                var id = new XElement(Cbc + "ID", delivery.LocationId);
                if (delivery.LocationScheme is not null)
                    id.SetAttributeValue("schemeID", delivery.LocationScheme);
                location.Add(id);
            }
            if (delivery.Address is not null)
                location.Add(UblAddress("Address", delivery.Address));
            node.Add(location);
        }
        if (delivery?.Name is not null)
            node.Add(new XElement(Cac + "DeliveryParty", new XElement(Cac + "PartyName", new XElement(Cbc + "Name", delivery.Name))));
        root.Add(node);
    }

    private static void AddUblPayee(XElement root, InvoicePayee? payee)
    {
        if (payee is null)
            return;
        var party = new XElement(Cac + "PayeeParty");
        if (payee.Id is not null)
        {
            var id = new XElement(Cbc + "ID", payee.Id);
            if (payee.IdScheme is not null)
                id.SetAttributeValue("schemeID", payee.IdScheme);
            party.Add(new XElement(Cac + "PartyIdentification", id));
        }
        if (payee.Name is not null)
            party.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", payee.Name)));
        if (payee.LegalRegistrationId is not null)
        {
            var id = new XElement(Cbc + "CompanyID", payee.LegalRegistrationId);
            if (payee.LegalRegistrationScheme is not null)
                id.SetAttributeValue("schemeID", payee.LegalRegistrationScheme);
            party.Add(new XElement(Cac + "PartyLegalEntity", id));
        }
        root.Add(party);
    }

    private static XElement UblAdditionalPayment(InvoiceAdditionalPayment entry)
    {
        var node = new XElement(Cac + "PaymentMeans");
        Add(node, Cbc + "PaymentMeansCode", entry.Payment?.MeansCode);
        Add(node, Cbc + "InstructionNote", entry.Information);
        Add(node, Cbc + "PaymentID", entry.PaymentReference);
        if (entry.Card is { } card)
        {
            if (string.IsNullOrEmpty(card.PrimaryAccountNumber) || card.PrimaryAccountNumber[0] is < '0' or > '9')
                throw new ArgumentException("A card account requires an initial network digit for UBL.");
            var cardNode = new XElement(Cac + "CardAccount", new XElement(Cbc + "PrimaryAccountNumberID", card.PrimaryAccountNumber), new XElement(Cbc + "NetworkID", card.PrimaryAccountNumber[..1]));
            Add(cardNode, Cbc + "HolderName", card.HolderName);
            node.Add(cardNode);
        }
        if (entry.Payment?.AccountId is not null || entry.AccountName is not null || entry.Payment?.FinancialInstitutionId is not null)
        {
            var account = new XElement(Cac + "PayeeFinancialAccount");
            Add(account, Cbc + "ID", entry.Payment?.AccountId);
            Add(account, Cbc + "Name", entry.AccountName);
            if (entry.Payment?.FinancialInstitutionId is { } institution)
                account.Add(new XElement(Cac + "FinancialInstitutionBranch", new XElement(Cbc + "ID", institution)));
            node.Add(account);
        }
        if (entry.MandateId is not null || entry.DebitedAccountId is not null)
        {
            var mandate = new XElement(Cac + "PaymentMandate");
            Add(mandate, Cbc + "ID", entry.MandateId);
            if (entry.DebitedAccountId is not null)
                mandate.Add(new XElement(Cac + "PayerFinancialAccount", new XElement(Cbc + "ID", entry.DebitedAccountId)));
            node.Add(mandate);
        }
        return node;
    }

    private static void AddUblCreditor(XElement root, string? identifier, CreditorParty? party)
    {
        if (identifier is null && party is null)
            return;
        if (identifier is null || party is null)
            throw new ArgumentException("UBL creditor identifier requires an explicit seller or payee.");
        var target = party == CreditorParty.Seller ? root.Element(Cac + "AccountingSupplierParty")?.Element(Cac + "Party") : root.Element(Cac + "PayeeParty");
        if (target is null)
            throw new ArgumentException("The selected UBL creditor party is missing.");
        var identification = new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", new XAttribute("schemeID", "SEPA"), identifier));
        var previous = target.Elements(Cac + "PartyIdentification").LastOrDefault();
        if (previous is not null)
            previous.AddAfterSelf(identification);
        else if (target.Element(Cbc + "EndpointID") is { } endpoint)
            endpoint.AddAfterSelf(identification);
        else
            target.AddFirst(identification);
    }

    private static string? EncodeUblNote(string? text, string? subject)
    {
        if (text is null)
            return null;
        if (subject is null)
            return text;
        var parsed = DecodeUblNote(text);
        if (parsed.Subject is null)
            return "#" + subject + "#" + text;
        if (parsed.Subject != subject)
            throw new ArgumentException("The note prefix conflicts with its subject code.");
        return text;
    }

    private static XElement WriteUbl(InvoiceDocument d, XNamespace rootNs, string rootName)
    {
        var root = new XElement(rootNs + rootName,
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc), new XAttribute(XNamespace.Xmlns + "cac", Cac));
        Add(root, Cbc + "CustomizationID", d.CustomizationId);
        Add(root, Cbc + "ProfileID", d.ProcessId);
        Add(root, Cbc + "ID", d.Id);
        if (d.IsCopy is not null)
            Add(root, Cbc + "CopyIndicator", XmlConvert.ToString(d.IsCopy.Value));
        Add(root, Cbc + "IssueDate", d.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (d.Syntax == InvoiceSyntax.UblInvoice)
            Add(root, Cbc + "DueDate", d.DueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (d.Syntax == InvoiceSyntax.UblCreditNote)
            Add(root, Cbc + "TaxPointDate", d.TaxPointDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add(root, Cbc + (d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), d.TypeCode);
        Add(root, Cbc + "Note", EncodeUblNote(d.Note, d.NoteSubjectCode));
        for (var i = 0; i < d.AdditionalNotes.Count; i++)
            Add(root, Cbc + "Note", EncodeUblNote(d.AdditionalNotes[i], d.AdditionalNoteSubjectCodes.Count == 0 ? null : d.AdditionalNoteSubjectCodes[i]));
        if (d.Syntax == InvoiceSyntax.UblInvoice)
            Add(root, Cbc + "TaxPointDate", d.TaxPointDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add(root, Cbc + "DocumentCurrencyCode", d.CurrencyCode);
        Add(root, Cbc + "TaxCurrencyCode", d.TaxAccountingCurrencyCode);
        Add(root, Cbc + "AccountingCost", d.BuyerAccountingReference);
        Add(root, Cbc + "BuyerReference", d.BuyerReference);
        if (d.PeriodStart is not null || d.PeriodEnd is not null || d.TaxPointDateCode is not null)
        {
            var period = new XElement(Cac + "InvoicePeriod");
            Add(period, Cbc + "StartDate", d.PeriodStart?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add(period, Cbc + "EndDate", d.PeriodEnd?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add(period, Cbc + "DescriptionCode", d.TaxPointDateCode);
            root.Add(period);
        }
        if (d.PurchaseOrderReference is not null || d.SalesOrderReference is not null)
        {
            var order = new XElement(Cac + "OrderReference");
            Add(order, Cbc + "ID", d.PurchaseOrderReference);
            Add(order, Cbc + "SalesOrderID", d.SalesOrderReference);
            root.Add(order);
        }
        if (d.ReferencedInvoiceId is not null || d.ReferencedInvoiceDate is not null)
        {
            var reference = new XElement(Cac + "InvoiceDocumentReference");
            Add(reference, Cbc + "ID", d.ReferencedInvoiceId);
            Add(reference, Cbc + "IssueDate", d.ReferencedInvoiceDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            root.Add(new XElement(Cac + "BillingReference", reference));
        }
        foreach (var preceding in d.AdditionalInvoiceReferences)
        {
            var reference = new XElement(Cac + "InvoiceDocumentReference");
            Add(reference, Cbc + "ID", preceding.Id);
            Add(reference, Cbc + "IssueDate", preceding.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            root.Add(new XElement(Cac + "BillingReference", reference));
        }
        if (d.DespatchAdviceReference is not null)
            root.Add(new XElement(Cac + "DespatchDocumentReference", new XElement(Cbc + "ID", d.DespatchAdviceReference)));
        if (d.ReceivingAdviceReference is not null)
            root.Add(new XElement(Cac + "ReceiptDocumentReference", new XElement(Cbc + "ID", d.ReceivingAdviceReference)));
        if (d.Syntax == InvoiceSyntax.UblInvoice && d.TenderReference is not null)
            root.Add(new XElement(Cac + "OriginatorDocumentReference", new XElement(Cbc + "ID", d.TenderReference)));
        if (d.ContractReference is not null)
            root.Add(new XElement(Cac + "ContractDocumentReference", new XElement(Cbc + "ID", d.ContractReference)));
        foreach (var document in d.SupportingDocuments)
        {
            var reference = new XElement(Cac + "AdditionalDocumentReference");
            Add(reference, Cbc + "ID", document.Id);
            Add(reference, Cbc + "DocumentDescription", document.Description);
            if (document.Uri is not null || document.Content is not null)
            {
                var attachment = new XElement(Cac + "Attachment");
                if (document.Content is not null)
                    attachment.Add(new XElement(Cbc + "EmbeddedDocumentBinaryObject", new XAttribute("mimeCode", document.MimeType!), new XAttribute("filename", document.FileName!), Convert.ToBase64String(document.Content)));
                if (document.Uri is not null)
                    attachment.Add(new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", document.Uri)));
                reference.Add(attachment);
            }
            root.Add(reference);
        }
        if (d.InvoicedObjectId is not null)
        {
            var id = new XElement(Cbc + "ID", d.InvoicedObjectId);
            if (d.InvoicedObjectScheme is not null)
                id.SetAttributeValue("schemeID", d.InvoicedObjectScheme);
            root.Add(new XElement(Cac + "AdditionalDocumentReference", id, new XElement(Cbc + "DocumentTypeCode", "130")));
        }
        if (d.ProjectReference is not null)
        {
            if (d.Syntax == InvoiceSyntax.UblCreditNote)
                root.Add(new XElement(Cac + "AdditionalDocumentReference", new XElement(Cbc + "ID", d.ProjectReference), new XElement(Cbc + "DocumentTypeCode", "50")));
            else
                root.Add(new XElement(Cac + "ProjectReference", new XElement(Cbc + "ID", d.ProjectReference)));
        }
        if (d.Syntax == InvoiceSyntax.UblCreditNote && d.TenderReference is not null)
            root.Add(new XElement(Cac + "OriginatorDocumentReference", new XElement(Cbc + "ID", d.TenderReference)));
        AddParty(root, "AccountingSupplierParty", d.Seller);
        AddParty(root, "AccountingCustomerParty", d.Buyer);
        AddUblPayee(root, d.Payee);
        AddUblCreditor(root, d.CreditorIdentifier, d.CreditorIdentifierParty);
        AddUblTaxRepresentative(root, d.TaxRepresentative);
        AddUblDelivery(root, d.Delivery, d.DeliveryDate);
        if (d.Payment is not null || d.PaymentReference is not null || d.PaymentAccountName is not null || d.PaymentMeansText is not null || d.PaymentCard is not null || d.DirectDebit is not null || d.Syntax == InvoiceSyntax.UblCreditNote && d.DueDate is not null)
        {
            var payment = new XElement(Cac + "PaymentMeans");
            Add(payment, Cbc + "PaymentMeansCode", d.Payment?.MeansCode);
            if (d.Syntax == InvoiceSyntax.UblCreditNote)
                Add(payment, Cbc + "PaymentDueDate", d.DueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add(payment, Cbc + "InstructionNote", d.PaymentMeansText);
            Add(payment, Cbc + "PaymentID", d.PaymentReference);
            if (d.PaymentCard is { } card)
            {
                if (string.IsNullOrEmpty(card.PrimaryAccountNumber) || card.PrimaryAccountNumber[0] is < '0' or > '9')
                    throw new ArgumentException("A card account requires an initial network digit for UBL.");
                var cardNode = new XElement(Cac + "CardAccount", new XElement(Cbc + "PrimaryAccountNumberID", card.PrimaryAccountNumber), new XElement(Cbc + "NetworkID", card.PrimaryAccountNumber[..1]));
                Add(cardNode, Cbc + "HolderName", card.HolderName);
                payment.Add(cardNode);
            }
            if (d.PaymentAccountName is not null || d.Payment is not null && (d.Payment.AccountId is not null || d.Payment.FinancialInstitutionId is not null))
            {
                var account = new XElement(Cac + "PayeeFinancialAccount");
                Add(account, Cbc + "ID", d.Payment?.AccountId);
                Add(account, Cbc + "Name", d.PaymentAccountName);
                if (d.Payment?.FinancialInstitutionId is { } institutionId)
                    account.Add(new XElement(Cac + "FinancialInstitutionBranch", new XElement(Cbc + "ID", institutionId)));
                payment.Add(account);
            }
            if (d.DirectDebit is { } debit)
            {
                var mandate = new XElement(Cac + "PaymentMandate");
                Add(mandate, Cbc + "ID", debit.MandateId);
                if (debit.DebitedAccountId is not null)
                    mandate.Add(new XElement(Cac + "PayerFinancialAccount", new XElement(Cbc + "ID", debit.DebitedAccountId)));
                payment.Add(mandate);
            }
            root.Add(payment);
        }
        foreach (var additionalPayment in d.AdditionalPayments)
            root.Add(UblAdditionalPayment(additionalPayment));
        if (d.PaymentTerms is not null)
            root.Add(new XElement(Cac + "PaymentTerms", new XElement(Cbc + "Note", d.PaymentTerms)));
        foreach (var adjustment in d.Adjustments)
            root.Add(UblAdjustment(adjustment, d.CurrencyCode));
        var lineElements = new List<XElement>();
        foreach (var line in d.Lines)
        {
            var lineName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine";
            var quantityName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoicedQuantity" : "CreditedQuantity";
            var element = new XElement(Cac + lineName);
            Add(element, Cbc + "ID", line.Id);
            Add(element, Cbc + "Note", line.LineNote);
            if (line.Quantity is not null)
            {
                var quantity = new XElement(Cbc + quantityName, Format(line.Quantity));
                if (line.UnitCode is not null)
                    quantity.SetAttributeValue("unitCode", line.UnitCode);
                element.Add(quantity);
            }
            AddAmount(element, "LineExtensionAmount", line.NetAmount, d.CurrencyCode);
            Add(element, Cbc + "AccountingCost", line.BuyerAccountingReference);
            if (line.PeriodStart is not null || line.PeriodEnd is not null)
            {
                var period = new XElement(Cac + "InvoicePeriod");
                Add(period, Cbc + "StartDate", line.PeriodStart?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                Add(period, Cbc + "EndDate", line.PeriodEnd?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                element.Add(period);
            }
            if (line.PurchaseOrderLineId is not null)
                element.Add(new XElement(Cac + "OrderLineReference", new XElement(Cbc + "LineID", line.PurchaseOrderLineId)));
            if (line.InvoicedObjectId is not null)
            {
                var id = new XElement(Cbc + "ID", line.InvoicedObjectId);
                if (line.InvoicedObjectScheme is not null)
                    id.SetAttributeValue("schemeID", line.InvoicedObjectScheme);
                element.Add(new XElement(Cac + "DocumentReference", id, new XElement(Cbc + "DocumentTypeCode", "130")));
            }
            if (line.Adjustments is not null)
                foreach (var adjustment in line.Adjustments)
                    element.Add(UblAdjustment(adjustment, d.CurrencyCode));
            var item = new XElement(Cac + "Item");
            Add(item, Cbc + "Description", line.ItemDetail);
            Add(item, Cbc + "Name", line.Description);
            if (line.BuyerItemId is not null)
                item.Add(new XElement(Cac + "BuyersItemIdentification", new XElement(Cbc + "ID", line.BuyerItemId)));
            if (line.SellerItemId is not null)
                item.Add(new XElement(Cac + "SellersItemIdentification", new XElement(Cbc + "ID", line.SellerItemId)));
            if (line.StandardItemId is not null)
            {
                var itemId = new XElement(Cbc + "ID", line.StandardItemId);
                if (line.StandardItemScheme is not null)
                    itemId.SetAttributeValue("schemeID", line.StandardItemScheme);
                item.Add(new XElement(Cac + "StandardItemIdentification", itemId));
            }
            if (line.OriginCountryCode is not null)
                item.Add(new XElement(Cac + "OriginCountry", new XElement(Cbc + "IdentificationCode", line.OriginCountryCode)));
            if (line.Classifications is not null)
                foreach (var classification in line.Classifications)
                {
                    var code = new XElement(Cbc + "ItemClassificationCode", classification.Code ?? "");
                    if (classification.Scheme is not null)
                        code.SetAttributeValue("listID", classification.Scheme);
                    if (classification.SchemeVersion is not null)
                        code.SetAttributeValue("listVersionID", classification.SchemeVersion);
                    item.Add(new XElement(Cac + "CommodityClassification", code));
                }
            if (line.TaxCategoryCode is not null)
            {
                var category = new XElement(Cac + "ClassifiedTaxCategory");
                Add(category, Cbc + "ID", line.TaxCategoryCode);
                Add(category, Cbc + "Percent", Format(line.TaxPercent));
                if (line.TaxSchemeCode is not null)
                    category.Add(new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", line.TaxSchemeCode)));
                item.Add(category);
            }
            foreach (var attribute in line.Attributes)
            {
                var property = new XElement(Cac + "AdditionalItemProperty");
                Add(property, Cbc + "Name", attribute.Name);
                Add(property, Cbc + "Value", attribute.Value);
                item.Add(property);
            }
            element.Add(item);
            var price = new XElement(Cac + "Price");
            AddAmount(price, "PriceAmount", line.UnitPrice, d.CurrencyCode);
            if (line.PriceBaseQuantity is not null)
            {
                var basis = new XElement(Cbc + "BaseQuantity", Format(line.PriceBaseQuantity));
                if (line.PriceBaseUnitCode is not null)
                    basis.SetAttributeValue("unitCode", line.PriceBaseUnitCode);
                price.Add(basis);
            }
            if (line.GrossUnitPrice is not null || line.PriceDiscountAmount is not null)
            {
                var priceDiscount = new XElement(Cac + "AllowanceCharge", new XElement(Cbc + "ChargeIndicator", "false"));
                AddAmount(priceDiscount, "Amount", line.PriceDiscountAmount, d.CurrencyCode);
                AddAmount(priceDiscount, "BaseAmount", line.GrossUnitPrice, d.CurrencyCode);
                price.Add(priceDiscount);
            }
            element.Add(price);
            lineElements.Add(element);
        }
        if (d.TaxSubtotals.Count > 0 || d.Totals?.TaxAmount is not null)
        {
            var total = new XElement(Cac + "TaxTotal");
            AddAmount(total, "TaxAmount", d.Totals?.TaxAmount, d.CurrencyCode);
            foreach (var t in d.TaxSubtotals)
            {
                var sub = new XElement(Cac + "TaxSubtotal");
                AddAmount(sub, "TaxableAmount", t.TaxableAmount, d.CurrencyCode);
                AddAmount(sub, "TaxAmount", t.TaxAmount, d.CurrencyCode);
                var category = new XElement(Cac + "TaxCategory");
                Add(category, Cbc + "ID", t.CategoryCode);
                Add(category, Cbc + "Percent", Format(t.Percent));
                Add(category, Cbc + "TaxExemptionReasonCode", t.ExemptionReasonCode);
                Add(category, Cbc + "TaxExemptionReason", t.ExemptionReason);
                if (t.TaxSchemeCode is not null)
                    category.Add(new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", t.TaxSchemeCode)));
                sub.Add(category);
                total.Add(sub);
            }
            root.Add(total);
        }
        if (d.TaxAccountingAmount is not null)
        {
            var accountingTax = new XElement(Cac + "TaxTotal");
            AddAmount(accountingTax, "TaxAmount", d.TaxAccountingAmount, d.TaxAccountingCurrencyCode);
            root.Add(accountingTax);
        }
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var total = new XElement(Cac + "LegalMonetaryTotal");
            AddAmount(total, "LineExtensionAmount", t.LineExtensionAmount, d.CurrencyCode);
            AddAmount(total, "TaxExclusiveAmount", t.TaxExclusiveAmount, d.CurrencyCode);
            AddAmount(total, "TaxInclusiveAmount", t.TaxInclusiveAmount, d.CurrencyCode);
            AddAmount(total, "AllowanceTotalAmount", t.AllowanceTotalAmount, d.CurrencyCode);
            AddAmount(total, "ChargeTotalAmount", t.ChargeTotalAmount, d.CurrencyCode);
            AddAmount(total, "PrepaidAmount", t.PrepaidAmount, d.CurrencyCode);
            AddAmount(total, "PayableRoundingAmount", t.PayableRoundingAmount, d.CurrencyCode);
            AddAmount(total, "PayableAmount", t.PayableAmount, d.CurrencyCode);
            root.Add(total);
        }
        root.Add(lineElements);
        return root;
    }

    private static XElement UblAdjustment(InvoiceAdjustment adjustment, string? currency)
    {
        var node = new XElement(Cac + "AllowanceCharge");
        if (adjustment.IsCharge is not null)
            Add(node, Cbc + "ChargeIndicator", XmlConvert.ToString(adjustment.IsCharge.Value));
        Add(node, Cbc + "AllowanceChargeReasonCode", adjustment.ReasonCode);
        Add(node, Cbc + "AllowanceChargeReason", adjustment.Reason);
        Add(node, Cbc + "MultiplierFactorNumeric", Format(adjustment.Percent));
        AddAmount(node, "Amount", adjustment.Amount, currency);
        AddAmount(node, "BaseAmount", adjustment.BaseAmount, currency);
        if (adjustment.TaxCategoryCode is not null || adjustment.TaxPercent is not null || adjustment.TaxSchemeCode is not null)
        {
            var category = new XElement(Cac + "TaxCategory");
            Add(category, Cbc + "ID", adjustment.TaxCategoryCode);
            Add(category, Cbc + "Percent", Format(adjustment.TaxPercent));
            if (adjustment.TaxSchemeCode is not null)
                category.Add(new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", adjustment.TaxSchemeCode)));
            node.Add(category);
        }
        return node;
    }

    private static void AddParty(XElement root, string name, InvoiceParty? party)
    {
        if (party is null)
            return;
        var node = new XElement(Cac + name, new XElement(Cac + "Party"));
        var p = node.Element(Cac + "Party")!;
        if (party.EndpointId is not null)
        {
            var endpoint = new XElement(Cbc + "EndpointID", party.EndpointId);
            if (party.EndpointScheme is not null)
                endpoint.SetAttributeValue("schemeID", party.EndpointScheme);
            p.Add(endpoint);
        }
        if (party.PartyLocalId is not null)
            p.Add(new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", party.PartyLocalId)));
        if (party.PartyGlobalId is not null)
        {
            var id = new XElement(Cbc + "ID", party.PartyGlobalId);
            if (party.PartyGlobalScheme is not null)
                id.SetAttributeValue("schemeID", party.PartyGlobalScheme);
            p.Add(new XElement(Cac + "PartyIdentification", id));
        }
        foreach (var extra in party.AdditionalIdentifiers)
        {
            var id = new XElement(Cbc + "ID", extra.Value);
            if (extra.Scheme is not null)
                id.SetAttributeValue("schemeID", extra.Scheme);
            p.Add(new XElement(Cac + "PartyIdentification", id));
        }
        if (party.TradingName is not null)
            p.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", party.TradingName)));
        if (HasAddress(party))
        {
            var address = new XElement(Cac + "PostalAddress");
            Add(address, Cbc + "StreetName", party.Street);
            Add(address, Cbc + "AdditionalStreetName", party.AdditionalStreet);
            Add(address, Cbc + "CityName", party.City);
            Add(address, Cbc + "PostalZone", party.PostalCode);
            Add(address, Cbc + "CountrySubentity", party.Region);
            if (party.ThirdAddressLine is not null)
                address.Add(new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", party.ThirdAddressLine)));
            if (party.CountryCode is not null)
                address.Add(new XElement(Cac + "Country", new XElement(Cbc + "IdentificationCode", party.CountryCode)));
            p.Add(address);
        }
        if (party.VatId is not null)
            p.Add(new XElement(Cac + "PartyTaxScheme", new XElement(Cbc + "CompanyID", party.VatId), new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", "VAT"))));
        if (party.TaxRegistrationId is not null)
            p.Add(new XElement(Cac + "PartyTaxScheme", new XElement(Cbc + "CompanyID", party.TaxRegistrationId), new XElement(Cac + "TaxScheme", new XElement(Cbc + "ID", party.TaxRegistrationScheme ?? "FC"))));
        if (party.Name is not null || party.CompanyId is not null || party.LegalInformation is not null)
        {
            var legal = new XElement(Cac + "PartyLegalEntity");
            Add(legal, Cbc + "RegistrationName", party.Name);
            if (party.CompanyId is not null)
            {
                var id = new XElement(Cbc + "CompanyID", party.CompanyId);
                if (party.CompanyScheme is not null)
                    id.SetAttributeValue("schemeID", party.CompanyScheme);
                legal.Add(id);
            }
            Add(legal, Cbc + "CompanyLegalForm", party.LegalInformation);
            p.Add(legal);
        }
        if (party.ContactName is not null || party.ContactTelephone is not null || party.ContactEmail is not null)
        {
            var contact = new XElement(Cac + "Contact");
            Add(contact, Cbc + "Name", party.ContactName);
            Add(contact, Cbc + "Telephone", party.ContactTelephone);
            Add(contact, Cbc + "ElectronicMail", party.ContactEmail);
            p.Add(contact);
        }
        root.Add(node);
    }

}
