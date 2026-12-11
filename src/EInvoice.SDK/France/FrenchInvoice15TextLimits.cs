// Checks selected AFNOR 1.5 text-field limits in the mapped invoice syntaxes.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks selected text lengths; this does not validate the complete profile.</summary>
public static class FrenchInvoice15TextLimits
{
    /// <summary>Checks item-name and header delivery-address text limits.</summary>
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
            IEnumerable<XElement> names, addresses, vatReasons, lineDeliveryNames, lineDeliveryAddresses, lineVatReasons;
            var identifiers = new List<(string Id, XElement Value, int Maximum)>();
            void AddIdentifiers(string id, IEnumerable<XElement> values, int maximum) => identifiers.AddRange(values.Select(value => (id, value, maximum)));
            bool ciiDocument;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                ciiDocument = true;
                names = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "IncludedSupplyChainTradeLineItem"))
                    .SelectMany(line => line.Elements(ram + "SpecifiedTradeProduct")).SelectMany(product => product.Elements(ram + "Name"));
                addresses = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "ApplicableHeaderTradeDelivery"))
                    .SelectMany(delivery => delivery.Elements(ram + "ShipToTradeParty")).SelectMany(party => party.Elements(ram + "PostalTradeAddress"));
                var lineDeliveries = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "IncludedSupplyChainTradeLineItem"))
                    .SelectMany(line => line.Elements(ram + "SpecifiedLineTradeDelivery")).SelectMany(delivery => delivery.Elements(ram + "ShipToTradeParty"));
                lineDeliveryNames = lineDeliveries.SelectMany(party => party.Elements(ram + "Name"));
                lineDeliveryAddresses = lineDeliveries.SelectMany(party => party.Elements(ram + "PostalTradeAddress"));
                lineVatReasons = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "IncludedSupplyChainTradeLineItem"))
                    .SelectMany(line => line.Elements(ram + "SpecifiedLineTradeSettlement")).SelectMany(s => s.Elements(ram + "ApplicableTradeTax"))
                    .Where(tax => (string?)tax.Element(ram + "TypeCode") is null or "VAT").SelectMany(tax => tax.Elements(ram + "ExemptionReason"));
                vatReasons = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "ApplicableHeaderTradeSettlement"))
                    .SelectMany(settlement => settlement.Elements(ram + "ApplicableTradeTax"))
                    .Where(tax => (string?)tax.Element(ram + "TypeCode") is null or "VAT")
                    .SelectMany(tax => tax.Elements(ram + "ExemptionReason"));
                AddIdentifiers("BT-24", root.Elements(cii + "ExchangedDocumentContext").SelectMany(context => context.Elements(ram + "GuidelineSpecifiedDocumentContextParameter")).SelectMany(parameter => parameter.Elements(ram + "ID")), 255);
                var agreements = root.Elements(cii + "SupplyChainTradeTransaction").SelectMany(t => t.Elements(ram + "ApplicableHeaderTradeAgreement"));
                foreach (var (id, partyName) in new[] { ("BT-31", "SellerTradeParty"), ("BT-48", "BuyerTradeParty"), ("BT-63", "SellerTaxRepresentativeTradeParty") })
                    AddIdentifiers(id, agreements.SelectMany(agreement => agreement.Elements(ram + partyName)).SelectMany(party => party.Elements(ram + "SpecifiedTaxRegistration"))
                        .SelectMany(registration => registration.Elements(ram + "ID")).Where(value => (string?)value.Attribute("schemeID") == "VA"), 18);
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                ciiDocument = false;
                names = root.Elements().Where(line => line.Name == cac + "InvoiceLine" || line.Name == cac + "CreditNoteLine")
                    .SelectMany(line => line.Elements(cac + "Item")).SelectMany(item => item.Elements(cbc + "Name"));
                addresses = root.Elements(cac + "Delivery").SelectMany(delivery => delivery.Elements(cac + "DeliveryLocation"))
                    .SelectMany(location => location.Elements(cac + "Address"));
                var lineDeliveries = root.Elements().Where(line => line.Name == cac + "InvoiceLine" || line.Name == cac + "CreditNoteLine")
                    .SelectMany(line => line.Elements(cac + "Delivery"));
                lineDeliveryNames = lineDeliveries.SelectMany(delivery => delivery.Elements(cac + "DeliveryParty")).SelectMany(party => party.Elements(cac + "PartyName"))
                    .SelectMany(party => party.Elements(cbc + "Name"));
                lineDeliveryAddresses = lineDeliveries.SelectMany(delivery => delivery.Elements(cac + "DeliveryLocation")).SelectMany(location => location.Elements(cac + "Address"));
                lineVatReasons = root.Elements().Where(line => line.Name == cac + "InvoiceLine" || line.Name == cac + "CreditNoteLine")
                    .SelectMany(line => line.Elements(cac + "Item")).SelectMany(item => item.Elements(cac + "ClassifiedTaxCategory"))
                    .Where(category => (string?)category.Element(cac + "TaxScheme")?.Element(cbc + "ID") is null or "VAT")
                    .SelectMany(category => category.Elements(cbc + "TaxExemptionReason"));
                vatReasons = root.Elements(cac + "TaxTotal").SelectMany(total => total.Elements(cac + "TaxSubtotal"))
                    .SelectMany(subtotal => subtotal.Elements(cac + "TaxCategory"))
                    .Where(category => (string?)category.Element(cac + "TaxScheme")?.Element(cbc + "ID") is null or "VAT")
                    .SelectMany(category => category.Elements(cbc + "TaxExemptionReason"));
                AddIdentifiers("BT-24", root.Elements(cbc + "CustomizationID"), 255);
                foreach (var (id, partyName) in new[] { ("BT-31", "AccountingSupplierParty"), ("BT-48", "AccountingCustomerParty"), ("BT-63", "TaxRepresentativeParty") })
                {
                    var parties = root.Elements(cac + partyName);
                    if (partyName != "TaxRepresentativeParty") parties = parties.SelectMany(party => party.Elements(cac + "Party"));
                    AddIdentifiers(id, parties.SelectMany(party => party.Elements(cac + "PartyTaxScheme"))
                        .Where(scheme => (string?)scheme.Element(cac + "TaxScheme")?.Element(cbc + "ID") == "VAT")
                        .SelectMany(scheme => scheme.Elements(cbc + "CompanyID")), 18);
                }
            }
            else throw new InvalidDataException("Unsupported invoice syntax.");
            if (names.Any(name => name.HasElements)) throw new InvalidDataException("Ambiguous item name.");
            var issues = new List<Issue>();
            foreach (var (id, value, maximum) in identifiers)
                if (FrenchBoundedXml.ExceedsCharacterLimit(value.Value, maximum) && !issues.Any(issue => issue.Rule == "AFNOR-1.5-LENGTH-" + id))
                    issues.Add(new Issue("france-invoice-1.5", "error", "An invoice identifier exceeds its French profile length limit.", "AFNOR-1.5-LENGTH-" + id));
            if (names.Any(name => FrenchBoundedXml.ExceedsCharacterLimit(name.Value, 255)))
                issues.Add(new Issue("france-invoice-1.5", "error", "An item name exceeds the French profile limit of 255 characters.", "AFNOR-1.5-LENGTH-BT-153"));
            if (vatReasons.Any(reason => FrenchBoundedXml.ExceedsCharacterLimit(reason.Value, 1024)))
                issues.Add(new Issue("france-invoice-1.5", "error", "A VAT exemption reason exceeds the French profile limit of 1024 characters.", "AFNOR-1.5-LENGTH-BT-120"));
            if (lineDeliveryNames.Any(name => FrenchBoundedXml.ExceedsCharacterLimit(name.Value, 100)))
                issues.Add(new Issue("france-invoice-1.5", "error", "A line delivery name exceeds the French profile limit of 100 characters.", "AFNOR-1.5-LENGTH-EXT-FR-FE-149"));
            if (lineVatReasons.Any(reason => FrenchBoundedXml.ExceedsCharacterLimit(reason.Value, 1024)))
                issues.Add(new Issue("france-invoice-1.5", "error", "A line VAT exemption reason exceeds the French profile limit of 1024 characters.", "AFNOR-1.5-LENGTH-EXT-FR-FE-178"));
            foreach (var address in addresses)
            {
                var fields = ciiDocument
                    ? new[] { ("BT-75", ram + "LineOne", 255), ("BT-76", ram + "LineTwo", 255), ("BT-165", ram + "LineThree", 255),
                        ("BT-77", ram + "CityName", 255), ("BT-78", ram + "PostcodeCode", 10), ("BT-79", ram + "CountrySubDivisionName", 255) }
                    : new[] { ("BT-75", cbc + "StreetName", 255), ("BT-76", cbc + "AdditionalStreetName", 255),
                        ("BT-77", cbc + "CityName", 255), ("BT-78", cbc + "PostalZone", 10), ("BT-79", cbc + "CountrySubentity", 255) };
                foreach (var (id, name, maximum) in fields)
                    if (address.Elements(name).Any(value => FrenchBoundedXml.ExceedsCharacterLimit(value.Value, maximum)) && !issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-" + id))
                        issues.Add(new Issue("france-invoice-1.5", "error", "A delivery-address field exceeds its French profile length limit.", "AFNOR-1.5-LENGTH-" + id));
                if (!ciiDocument && address.Elements(cac + "AddressLine").SelectMany(line => line.Elements(cbc + "Line"))
                    .Any(value => FrenchBoundedXml.ExceedsCharacterLimit(value.Value, 255)) && !issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-BT-165"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A delivery-address field exceeds its French profile length limit.", "AFNOR-1.5-LENGTH-BT-165"));
            }
            foreach (var address in lineDeliveryAddresses)
            {
                var fields = ciiDocument
                    ? new[] { ("151", ram + "LineOne", 255), ("152", ram + "LineTwo", 255), ("153", ram + "LineThree", 255), ("154", ram + "CityName", 255), ("155", ram + "PostcodeCode", 10), ("156", ram + "CountrySubDivisionName", 255) }
                    : new[] { ("151", cbc + "StreetName", 255), ("152", cbc + "AdditionalStreetName", 255), ("154", cbc + "CityName", 255), ("155", cbc + "PostalZone", 10), ("156", cbc + "CountrySubentity", 255) };
                foreach (var (id, name, maximum) in fields)
                    if (address.Elements(name).Any(value => FrenchBoundedXml.ExceedsCharacterLimit(value.Value, maximum)) && !issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-EXT-FR-FE-" + id))
                        issues.Add(new Issue("france-invoice-1.5", "error", "A line delivery-address field exceeds its French profile length limit.", "AFNOR-1.5-LENGTH-EXT-FR-FE-" + id));
                if (!ciiDocument && address.Elements(cac + "AddressLine").SelectMany(line => line.Elements(cbc + "Line"))
                    .Any(value => FrenchBoundedXml.ExceedsCharacterLimit(value.Value, 255)) && !issues.Any(i => i.Rule == "AFNOR-1.5-LENGTH-EXT-FR-FE-153"))
                    issues.Add(new Issue("france-invoice-1.5", "error", "A line delivery-address field exceeds its French profile length limit.", "AFNOR-1.5-LENGTH-EXT-FR-FE-153"));
            }
            var mappedFields = new HashSet<string>(StringComparer.Ordinal)
            {
                "AFNOR-1.5-LENGTH-BT-153", "AFNOR-1.5-LENGTH-BT-120",
                "AFNOR-1.5-LENGTH-BT-75", "AFNOR-1.5-LENGTH-BT-76", "AFNOR-1.5-LENGTH-BT-165",
                "AFNOR-1.5-LENGTH-BT-77", "AFNOR-1.5-LENGTH-BT-78", "AFNOR-1.5-LENGTH-BT-79",
                "AFNOR-1.5-LENGTH-EXT-FR-FE-149", "AFNOR-1.5-LENGTH-EXT-FR-FE-151",
                "AFNOR-1.5-LENGTH-EXT-FR-FE-152", "AFNOR-1.5-LENGTH-EXT-FR-FE-153",
                "AFNOR-1.5-LENGTH-EXT-FR-FE-154", "AFNOR-1.5-LENGTH-EXT-FR-FE-155", "AFNOR-1.5-LENGTH-EXT-FR-FE-156"
            };
            var mappedLimitFound = false;
            for (var index = 0; index < issues.Count; index++)
            {
                if (issues[index].Rule is not string rule || !mappedFields.Contains(rule)) continue;
                mappedLimitFound = true;
                issues[index] = issues[index] with { Severity = "information", Message = "The field exceeds a reporting-flow limit and requires the specified mapping." };
            }
            return new(!mappedLimitFound, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            return new(false, [new Issue("france-invoice-1.5", "error", "Invoice text limits could not be checked.")]);
        }
    }
}
