// Checks UBL VAT-inclusive calculations using input-bound external amounts.

using System.Numerics;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

internal static class FrenchInvoice15UblVatInclusiveSupplement
{
    private const string Profile = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private static readonly BigInteger Scale = new(1_000_000);

    internal static FrenchInvoice15BusinessResult Check(XElement root, byte[] xml, IReadOnlyDictionary<string, FrenchInvoice15VatInclusiveLine> supplied)
    {
        XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
        if (root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") &&
            root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
        var profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
        var currencies = root.Elements(cbc + "DocumentCurrencyCode").Take(2).ToArray();
        var ids = root.Elements(cbc + "ID").Take(2).ToArray();
        if (profiles.Length != 1 || profiles[0].HasElements || profiles[0].Value != Profile ||
            currencies.Length != 1 || currencies[0].HasElements || string.IsNullOrWhiteSpace(currencies[0].Value) ||
            ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) return Incomplete();
        var currency = currencies[0].Value;
        var documentId = ids[0].Value;
        var inputHash = Convert.ToHexString(SHA256.HashData(xml));
        var lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
        if (lines.Length > 10000) return Incomplete();
        var indexed = new Dictionary<string, (XElement Line, string? Subtype)>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var lineIds = line.Elements(cbc + "ID").Take(2).ToArray();
            var references = line.Elements(cac + "BillingReference").Elements(cac + "InvoiceDocumentReference")
                .Where(reference => reference.Elements(cbc + "ID").Any(id => id.Value == documentId)).ToArray();
            if (references.Any(reference => reference.Elements(cbc + "ID").Take(2).ToArray() is not [var id] || id.HasElements)) return Incomplete();
            var statuses = references.Elements(cbc + "DocumentStatusCode").Take(2).ToArray();
            if (lineIds.Length != 1 || lineIds[0].HasElements || string.IsNullOrWhiteSpace(lineIds[0].Value) ||
                statuses.Length > 1 || statuses.Any(status => status.HasElements || status.Value is not ("DETAIL" or "GROUP" or "INFORMATION")) ||
                !indexed.TryAdd(lineIds[0].Value, (line, statuses.SingleOrDefault()?.Value))) return Incomplete();
        }
        if (supplied.Keys.Any(key => !indexed.ContainsKey(key))) return Incomplete();
        var issues = new List<Issue>();
        var complete = true;
        foreach (var (lineId, entry) in indexed)
        {
            if (entry.Subtype is "GROUP" or "INFORMATION") continue;
            if (!supplied.TryGetValue(lineId, out var evidence)) { complete = false; continue; }
            if (!evidence.UsesVatInclusiveMethod) continue;
            var external = evidence.UblAmounts;
            if (external is null || external.InputSha256 is null || external.InputSha256.Length != 64 || !external.InputSha256.All(char.IsAsciiHexDigit) ||
                !string.Equals(external.InputSha256, inputHash, StringComparison.OrdinalIgnoreCase) || external.CurrencyCode != currency)
            { complete = false; continue; }
            var line = entry.Line;
            var grossOk = FrenchInvoice15VatInclusiveSupplement.Number(external.LineAmount, 2, out var gross);
            var prices = line.Elements(cac + "Price").Take(2).ToArray();
            var quantities = line.Elements(cbc + (root.Name.LocalName == "Invoice" ? "InvoicedQuantity" : "CreditedQuantity")).Take(2).ToArray();
            var bases = prices.Length == 1 ? prices[0].Elements(cbc + "BaseQuantity").Take(2).ToArray() : [];
            var adjustments = line.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
            var values = external.AdjustmentAmounts?.Take(10001).ToArray();
            var calculationOk = grossOk && prices.Length == 1 && quantities.Length == 1 && bases.Length <= 1 && adjustments.Length <= 10000 &&
                (values is null ? adjustments.Length == 0 : values.Length == adjustments.Length);
            BigInteger price = 0, quantity = 0, basis = Scale, sum = 0;
            if (!FrenchInvoice15VatInclusiveSupplement.Number(external.UnitPrice, 6, out price) || quantities.Length != 1 ||
                !FrenchInvoice15VatInclusiveSupplement.Number(quantities[0], 4, null, out quantity)) calculationOk = false;
            if (bases.Length == 1 && (!FrenchInvoice15VatInclusiveSupplement.Number(bases[0], 4, null, out basis) || basis <= 0)) calculationOk = false;
            var baseUnit = bases.Length == 1 ? (string?)bases[0].Attribute("unitCode") : null;
            var quantityUnit = quantities.Length == 1 ? (string?)quantities[0].Attribute("unitCode") : null;
            if (baseUnit is not null && (string.IsNullOrWhiteSpace(baseUnit) || string.IsNullOrWhiteSpace(quantityUnit) || baseUnit != quantityUnit)) calculationOk = false;
            if (values is not null && values.Length == adjustments.Length)
                for (var i = 0; i < adjustments.Length; i++)
                {
                    var flags = adjustments[i].Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                    if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                        !FrenchInvoice15VatInclusiveSupplement.Number(values[i], 2, out var amount)) { calculationOk = false; continue; }
                    sum += flags[0].Value.Trim() is "true" or "1" ? amount : -amount;
                }
            void Warn(string rule, string message)
            {
                var location = (IXmlLineInfo)line;
                issues.Add(new Issue("france-invoice-1.5", "warning", message, rule)
                {
                    Line = location.HasLineInfo() ? location.LineNumber : null,
                    Column = location.HasLineInfo() ? location.LinePosition : null
                });
            }
            if (calculationOk)
            {
                var matches = FrenchInvoice15VatInclusiveSupplement.CompareRounded(price * quantity + sum * basis, basis * 10_000, gross / 10_000);
                if (matches is null) complete = false;
                else if (matches == false) Warn("BR-FREXT-18", "Caller-supplied VAT-inclusive amounts differ from the rounded UBL line calculation.");
            }
            else complete = false;
            if (evidence.VatCharged is null) { complete = false; continue; }
            if (evidence.VatCharged == false) continue;
            var items = line.Elements(cac + "Item").Take(2).ToArray();
            var categories = items.Length == 1 ? items[0].Elements(cac + "ClassifiedTaxCategory").Take(10001).ToArray() : [];
            if (categories.Length > 10000 || categories.Any(category =>
                category.Elements(cac + "TaxScheme").Take(2).ToArray() is not [var scheme] ||
                scheme.Elements(cbc + "ID").Take(2).ToArray() is not [var taxId] || taxId.HasElements || string.IsNullOrWhiteSpace(taxId.Value)))
            { complete = false; continue; }
            var vatCategories = categories.Where(category => (string?)category.Element(cac + "TaxScheme")?.Element(cbc + "ID") == "VAT").Take(2).ToArray();
            var rates = vatCategories.Length == 1 ? vatCategories[0].Elements(cbc + "Percent").Take(2).ToArray() : [];
            var nets = line.Elements(cbc + "LineExtensionAmount").Take(2).ToArray();
            if (!grossOk || nets.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(nets[0], 2, currency, out var net) ||
                rates.Length != 1 || !FrenchInvoice15VatInclusiveSupplement.Number(rates[0], 2, null, out var rate) || rate < 0)
            { complete = false; continue; }
            var match = FrenchInvoice15VatInclusiveSupplement.CompareRounded(gross * 100 * Scale, (100 * Scale + rate) * 10_000, net / 10_000);
            if (match is null) complete = false;
            else if (match == false) Warn("BR-FREXT-19", "The UBL net amount differs from the caller-supplied VAT-inclusive amount and VAT rate.");
        }
        if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "UBL VAT-inclusive calculations require input-bound amounts and unambiguous line context."));
        return new(complete, issues.AsReadOnly());
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "UBL VAT-inclusive calculations require input-bound amounts and unambiguous line context.")]);
}
