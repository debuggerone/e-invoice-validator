// Reconciles nested GROUP line amounts against the next lower level.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks BR-FREXT-08 and BR-FXEXT-08 in the extended invoice profiles.</summary>
public static class FrenchExtendedGroupTotals15Supplement
{
    private const string FrenchProfile = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string FacturXProfile = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
    private sealed record Line(string Id, string? Parent, string? Subtype, XElement[] Amounts);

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
            static XElement? One(XElement? parent, XName name)
            {
                var fields = parent?.Elements(name).Take(2).ToArray() ?? [];
                if (fields.Length > 1) throw new InvalidDataException("Ambiguous line field.");
                return fields.SingleOrDefault();
            }
            static string? Value(XElement? element)
            {
                if (element?.HasElements == true) throw new InvalidDataException("Invalid line field.");
                return element?.Value;
            }
            XElement[] profiles, currencies, rawLines;
            Func<XElement, Line> map;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                var contexts = root.Elements(cii + "ExchangedDocumentContext").Take(2).ToArray();
                if (contexts.Length != 1) return Incomplete();
                var guidelines = contexts[0].Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Take(2).ToArray();
                if (guidelines.Length != 1) return Incomplete();
                profiles = guidelines[0].Elements(ram + "ID").Take(2).ToArray();
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1) return Incomplete();
                var tx = transactions[0];
                var settlements = tx.Elements(ram + "ApplicableHeaderTradeSettlement").Take(2).ToArray();
                if (settlements.Length > 1) return Incomplete();
                currencies = settlements.Elements(ram + "InvoiceCurrencyCode").Take(2).ToArray();
                rawLines = tx.Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
                map = line =>
                {
                    var document = One(line, ram + "AssociatedDocumentLineDocument");
                    var id = Value(One(document, ram + "LineID"));
                    if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Missing line identifier.");
                    var settlement = One(line, ram + "SpecifiedLineTradeSettlement");
                    var summation = One(settlement, ram + "SpecifiedTradeSettlementLineMonetarySummation");
                    return new(id, Value(One(document, ram + "ParentLineID")), Value(One(document, ram + "LineStatusReasonCode")),
                        summation?.Elements(ram + "LineTotalAmount").Take(2).ToArray() ?? []);
                };
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
                var documentId = Value(One(root, cbc + "ID"));
                rawLines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
                map = line =>
                {
                    var id = Value(One(line, cbc + "ID"));
                    if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Missing line identifier.");
                    var candidates = line.Elements(cac + "BillingReference").Where(reference =>
                        One(One(reference, cac + "InvoiceDocumentReference"), cbc + "DocumentStatusCode") is not null ||
                        One(One(reference, cac + "BillingReferenceLine"), cbc + "ID") is not null).ToArray();
                    if (string.IsNullOrWhiteSpace(documentId) && candidates.Length != 0) throw new InvalidDataException("Missing invoice identifier.");
                    if (candidates.Any(reference => string.IsNullOrWhiteSpace(Value(One(One(reference, cac + "InvoiceDocumentReference"), cbc + "ID")))))
                        throw new InvalidDataException("Unbound line reference.");
                    var matching = candidates.Where(reference => Value(One(One(reference, cac + "InvoiceDocumentReference"), cbc + "ID")) == documentId).Take(2).ToArray();
                    if (matching.Length > 1) throw new InvalidDataException("Ambiguous line reference.");
                    var reference = matching.SingleOrDefault();
                    var type = Value(One(One(reference, cac + "InvoiceDocumentReference"), cbc + "DocumentStatusCode"));
                    var parent = Value(One(One(reference, cac + "BillingReferenceLine"), cbc + "ID"));
                    return new(id, parent, type, line.Elements(cbc + "LineExtensionAmount").Take(2).ToArray());
                };
            }
            else return Incomplete();
            if (profiles.Length != 1 || profiles[0].HasElements || string.IsNullOrWhiteSpace(profiles[0].Value)) return Incomplete();
            var profile = profiles[0].Value;
            if (profile is not (FrenchProfile or FacturXProfile)) return new(true, []);
            if (profile == FacturXProfile && root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            if (rawLines.Length > 10000 || currencies.Length > 1 || currencies.Any(c => c.HasElements || string.IsNullOrWhiteSpace(c.Value))) return Incomplete();
            var currency = currencies.SingleOrDefault()?.Value;
            var lines = rawLines.Select(map).ToArray();
            if (lines.Select(l => l.Id).Distinct(StringComparer.Ordinal).Count() != lines.Length ||
                lines.Any(l => l.Subtype is not (null or "DETAIL" or "GROUP" or "INFORMATION"))) return Incomplete();
            var byId = lines.ToDictionary(l => l.Id, StringComparer.Ordinal);
            if (lines.Any(l => !string.IsNullOrWhiteSpace(l.Parent) && !byId.ContainsKey(l.Parent!))) return Incomplete();
            var state = new Dictionary<string, byte>(StringComparer.Ordinal);
            foreach (var start in lines)
            {
                var chain = new List<string>();
                var current = start;
                while (true)
                {
                    if (state.TryGetValue(current.Id, out var existing))
                    {
                        if (existing == 1) return Incomplete();
                        break;
                    }
                    state[current.Id] = 1;
                    chain.Add(current.Id);
                    if (string.IsNullOrWhiteSpace(current.Parent)) break;
                    current = byId[current.Parent!];
                }
                foreach (var id in chain) state[id] = 2;
            }
            var children = lines.Where(l => !string.IsNullOrWhiteSpace(l.Parent)).ToLookup(l => l.Parent!, StringComparer.Ordinal);
            var issues = new List<Issue>();
            var complete = true;
            var rule = profile == FacturXProfile ? "BR-FXEXT-08" : "BR-FREXT-08";
            bool Read(XElement field, out decimal amount)
            {
                amount = 0;
                var declared = (string?)field.Attribute("currencyID");
                return !field.HasElements && (declared is null || currency is not null && declared == currency) &&
                    FrenchCdar15Supplement.ValidAmount(field.Value) && decimal.TryParse(field.Value,
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
            }
            foreach (var group in lines.Where(l => l.Subtype == "GROUP"))
            {
                if (group.Amounts.Length == 0) continue;
                if (group.Amounts.Length != 1 || !Read(group.Amounts[0], out var actual)) { complete = false; continue; }
                decimal sum = 0;
                var valid = true;
                foreach (var child in children[group.Id].Where(l => l.Subtype is "DETAIL" or "GROUP"))
                {
                    if (child.Amounts.Length == 0)
                    {
                        if (issues.Count >= 1000) { complete = false; valid = false; break; }
                        issues.Add(new Issue("france-invoice-1.5", "error", "A child DETAIL or GROUP requires a line net amount when its parent GROUP has one.", rule));
                        valid = false;
                    }
                    else if (child.Amounts.Length != 1 || !Read(child.Amounts[0], out var value)) { complete = false; valid = false; }
                    else sum = checked(sum + value);
                }
                if (valid && actual != sum) issues.Add(new Issue("france-invoice-1.5", "error", "A GROUP net amount must equal the sum of its direct DETAIL and GROUP children.", rule));
                if (issues.Count >= 1000) { complete = false; break; }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some group amounts could not be assessed unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or OverflowException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Group totals could not be assessed unambiguously.")]);
}
