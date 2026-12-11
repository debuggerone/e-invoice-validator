// Checks each mapped delivery address against source-bound external context.
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>One externally established delivery-address fact. Null line ID selects the header; occurrence is one-based.</summary>
public sealed record FrenchDeliveryAddress15Evidence(string InputSha256, string? LineId, int Occurrence, bool? AddressDiffers)
{
    /// <summary>Whether this delivery requires its own address rather than one supplied at another location.</summary>
    public bool? RequiresOwnAddress { get; init; }
}

/// <summary>Checks selected BR-FR-14 address requirements; caller authenticates all external facts.</summary>
public static class FrenchDeliveryAddress15
{
    public static FrenchBusinessContext15Result Check(byte[] xml, FrenchBusinessContext15Evidence? context)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (context is null) return Missing();
        if (context.ValidationDate < new DateOnly(2027, 9, 1) || context.IsGoodsSupply == false) return new(true, []);
        if (context.IsGoodsSupply is null || xml.Length > FrenchBoundedXml.Limits.MaxBytes) return Missing();
        var snapshot = (byte[])xml.Clone();
        var hash = Convert.ToHexString(SHA256.HashData(snapshot));
        try
        {
            var root = FrenchBoundedXml.Load(snapshot);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
                root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Missing();
            var issues = new List<Issue>();
            var complete = true;
            void Unknown() { complete = false; }
            var locations = new Dictionary<(string? LineId, int Occurrence), XElement?>();
            var lineIds = new HashSet<string>(StringComparer.Ordinal);
            var ambiguousIds = new HashSet<string>(StringComparer.Ordinal);
            void Capture(string? id, IEnumerable<XElement> nodes)
            {
                var index = 0;
                foreach (var node in nodes.Take(10001))
                {
                    if (++index > 10000 || locations.Count >= 10000) { Unknown(); return; }
                    locations[(id, index)] = node;
                }
            }
            IEnumerable<XElement> lines;
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1) return Missing();
                Capture(null, transactions[0].Elements(ram + "ApplicableHeaderTradeDelivery"));
                lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem");
            }
            else
            {
                Capture(null, root.Elements(cac + "Delivery"));
                lines = root.Elements(root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine");
            }
            foreach (var line in lines.Take(10001))
            {
                if (lineIds.Count >= 10000) { Unknown(); break; }
                var deliveries = (isCii ? line.Elements(ram + "SpecifiedLineTradeDelivery") : line.Elements(cac + "Delivery")).Take(10001).ToArray();
                var ids = (isCii ? line.Elements(ram + "AssociatedDocumentLineDocument").Elements(ram + "LineID") : line.Elements(cbc + "ID")).Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value))
                { if (deliveries.Length > 0) Unknown(); continue; }
                var lineId = ids[0].Value;
                if (!lineIds.Add(lineId))
                {
                    ambiguousIds.Add(lineId);
                    foreach (var key in locations.Keys.Where(key => key.LineId == lineId).ToArray()) locations.Remove(key);
                    Unknown();
                    continue;
                }
                Capture(lineId, deliveries);
            }
            var facts = context.DeliveryAddresses;
            if (facts is null)
            {
                // Compatibility: the older context identifies just one location.
                facts = [new(hash, context.DeliveryLineId, 1, context.DeliveryAddressDiffers)];
            }
            if (facts.Count > 10000) return Missing();
            var supplied = new Dictionary<(string? LineId, int Occurrence), FrenchDeliveryAddress15Evidence>();
            var ambiguousFacts = new HashSet<(string? LineId, int Occurrence)>();
            foreach (var fact in facts)
            {
                if (fact is null || fact.Occurrence < 1 || fact.Occurrence > 10000 || fact.LineId is not null && string.IsNullOrWhiteSpace(fact.LineId) ||
                    !string.Equals(fact.InputSha256, hash, StringComparison.OrdinalIgnoreCase)) { Unknown(); continue; }
                var key = (fact.LineId, fact.Occurrence);
                if ((fact.LineId is not null && ambiguousIds.Contains(fact.LineId)) || ambiguousFacts.Contains(key)) { Unknown(); continue; }
                if (!supplied.TryAdd(key, fact)) { supplied.Remove(key); ambiguousFacts.Add(key); Unknown(); continue; }
                if (!locations.ContainsKey(key))
                {
                    if (fact.Occurrence == 1 && (fact.LineId is null || lineIds.Contains(fact.LineId))) locations[key] = null;
                    else { supplied.Remove(key); Unknown(); }
                }
            }
            if (locations.Count == 0) { Unknown(); }
            XElement? One(XElement? parent, XName name, ref bool ambiguous)
            {
                var values = parent?.Elements(name).Take(2).ToArray() ?? [];
                if (values.Length > 1) { ambiguous = true; return null; }
                return values.SingleOrDefault();
            }
            foreach (var (key, delivery) in locations)
            {
                if (!supplied.TryGetValue(key, out var fact) || fact.AddressDiffers is null) { Unknown(); continue; }
                if (fact.AddressDiffers == false) continue;
                var ambiguous = false;
                var address = isCii ? One(One(delivery, ram + "ShipToTradeParty", ref ambiguous), ram + "PostalTradeAddress", ref ambiguous)
                    : One(One(delivery, cac + "DeliveryLocation", ref ambiguous), cac + "Address", ref ambiguous);
                if (ambiguous) { Unknown(); continue; }
                var missing = false;
                XElement? Field(XElement? parent, XName name)
                {
                    var values = parent?.Elements(name).Take(2).ToArray() ?? [];
                    if (values.Length > 1 || values.Any(value => value.HasElements)) { ambiguous = true; return null; }
                    if (values.Length == 0 || string.IsNullOrWhiteSpace(values[0].Value)) missing = true;
                    return values.SingleOrDefault();
                }
                var street = Field(address, isCii ? ram + "LineOne" : cbc + "StreetName");
                var city = Field(address, isCii ? ram + "CityName" : cbc + "CityName");
                var postal = Field(address, isCii ? ram + "PostcodeCode" : cbc + "PostalZone");
                var countryAmbiguous = false;
                var countryParent = isCii ? address : One(address, cac + "Country", ref countryAmbiguous);
                var country = countryAmbiguous ? null : Field(countryParent, isCii ? ram + "CountryID" : cbc + "IdentificationCode");
                ambiguous |= countryAmbiguous;
                if (context.DeliveryAddresses is null && (Conflict(context.DeliveryAddressLine1, street) || Conflict(context.DeliveryCity, city) ||
                    Conflict(context.DeliveryPostalCode, postal) || Conflict(context.DeliveryCountry, country))) { Unknown(); continue; }
                if (ambiguous) Unknown();
                if (missing && (locations.Count > 1 || ambiguousIds.Count > 0) && fact.RequiresOwnAddress != true) { Unknown(); continue; }
                if (missing)
                {
                    if (issues.Count < 999) issues.Add(new Issue("france-business-context-1.5", "error", "A different goods-delivery address requires street, city, postal code and country.", "BR-FR-14"));
                    else Unknown();
                }
            }
            if (!complete) issues.Add(new Issue("france-business-context-1.5", "information", "Delivery address evidence is missing, mismatched or ambiguous.", "BR-FR-14"));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Missing(); }
    }

    private static bool Conflict(string? supplied, XElement? value) => supplied is not null && !string.Equals(supplied, value?.Value, StringComparison.Ordinal);
    private static FrenchBusinessContext15Result Missing() => new(false, [new Issue("france-business-context-1.5", "information", "Delivery address evidence is missing, mismatched or ambiguous.", "BR-FR-14")]);
}
