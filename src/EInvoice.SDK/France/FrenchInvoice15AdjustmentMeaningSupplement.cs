// Compares independently reviewed adjustment reason meanings.

using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks line adjustment text/code agreement using caller-reviewed, input-bound meanings.</summary>
public static class FrenchInvoice15AdjustmentMeaningSupplement
{
    private const string En = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string Fx = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml, FrenchInvoice15AdjustmentMeaningEvidence? evidence)
    {
        ArgumentNullException.ThrowIfNull(xml);
        xml = (byte[])xml.Clone();
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            var isInvoice = root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            var isCredit = root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            if (!isCii && !isInvoice && !isCredit) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements || profiles[0].Value is not (En or Basic or Ctc or Fx) ||
                (!isCii && profiles[0].Value is Basic or Fx)) return Incomplete();
            XElement[] lines;
            if (isCii)
            {
                var transactions = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (transactions.Length != 1) return Incomplete();
                lines = transactions[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else lines = root.Elements(cac + (isInvoice ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            if (evidence is not null && (evidence.Lines is null || evidence.Lines.Count > 10000 ||
                !string.Equals(evidence.InputSha256, Convert.ToHexString(SHA256.HashData(xml)), StringComparison.OrdinalIgnoreCase))) return Incomplete();
            var supplied = new Dictionary<string, IReadOnlyDictionary<int, bool>>(StringComparer.Ordinal);
            if (evidence is not null)
                foreach (var entry in evidence.Lines)
                {
                    if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null || entry.Value.Count > 10000 ||
                        entry.Value.Keys.Any(index => index < 0)) return Incomplete();
                    supplied.Add(entry.Key, new Dictionary<int, bool>(entry.Value));
                }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var issues = new List<Issue>();
            var complete = true;
            var lineIds = new Dictionary<XElement, string>();
            var idCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var line in lines)
            {
                var documents = isCii ? line.Elements(ram + "AssociatedDocumentLineDocument").Take(2).ToArray() : [];
                var ids = isCii ? (documents.Length == 1 ? documents[0].Elements(ram + "LineID").Take(2).ToArray() : []) : line.Elements(cbc + "ID").Take(2).ToArray();
                if (ids.Length != 1 || ids[0].HasElements || string.IsNullOrWhiteSpace(ids[0].Value)) { complete = false; continue; }
                var id = ids[0].Value;
                lineIds.Add(line, id);
                idCounts[id] = idCounts.GetValueOrDefault(id) + 1;
            }
            foreach (var line in lines)
            {
                if (issues.Count >= 1000) { complete = false; break; }
                if (!lineIds.TryGetValue(line, out var id) || idCounts[id] != 1) { complete = false; continue; }
                seen.Add(id);
                supplied.TryGetValue(id, out var reviewed);
                var settlements = isCii ? line.Elements(ram + "SpecifiedLineTradeSettlement").Take(2).ToArray() : [];
                if (isCii && settlements.Length > 1) { complete = false; continue; }
                var adjustments = isCii ? settlements.Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray() : line.Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                if (adjustments.Length > 10000) { complete = false; continue; }
                if (reviewed is not null && reviewed.Keys.Any(index => index >= adjustments.Length)) complete = false;
                for (var index = 0; index < adjustments.Length; index++)
                {
                    var adjustment = adjustments[index];
                    var reasons = adjustment.Elements(isCii ? ram + "Reason" : cbc + "AllowanceChargeReason").Take(2).ToArray();
                    var codes = adjustment.Elements(isCii ? ram + "ReasonCode" : cbc + "AllowanceChargeReasonCode").Take(2).ToArray();
                    if (reasons.Length > 1 || codes.Length > 1 || reasons.Any(item => item.HasElements || string.IsNullOrWhiteSpace(item.Value)) ||
                        codes.Any(item => item.HasElements || string.IsNullOrWhiteSpace(item.Value))) { complete = false; continue; }
                    if (reasons.Length == 0 || codes.Length == 0)
                    {
                        if (reviewed is not null && reviewed.ContainsKey(index)) complete = false;
                        continue;
                    }
                    var containers = isCii ? adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray() : [];
                    var flags = isCii ? (containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : []) : adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                    if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0") ||
                        reviewed is null || !reviewed.TryGetValue(index, out var matches)) { complete = false; continue; }
                    if (matches) continue;
                    var charge = flags[0].Value.Trim() is "true" or "1";
                    var rule = !charge ? "BR-CO-07" : profiles[0].Value switch { Ctc => "BR-FREXT-CO-08", Fx => "BR-FXEXT-CO-08", _ => "BR-CO-08" };
                    var position = (IXmlLineInfo)adjustment;
                    issues.Add(new Issue("france-invoice-1.5", "error", "The reviewed line adjustment reason and code have different meanings.", rule)
                    {
                        Line = position.HasLineInfo() ? position.LineNumber : null,
                        Column = position.HasLineInfo() ? position.LinePosition : null
                    });
                    if (issues.Count >= 1000) { complete = false; break; }
                }
            }
            if (supplied.Keys.Any(key => !seen.Contains(key))) complete = false;
            if (!complete) issues.Add(new Issue("france-invoice-1.5", "information", "Some line adjustment meanings require unambiguous input-bound review."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.5", "information", "Line adjustment meanings could not be checked.")]);
}
