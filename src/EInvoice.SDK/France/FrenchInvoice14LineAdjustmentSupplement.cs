// Checks selected line-level allowance and charge requirements.

using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Checks line adjustment amounts and reasons for identified line-based profiles.</summary>
public static class FrenchInvoice14LineAdjustmentSupplement
{
    private const string En16931 = "urn:cen.eu:en16931:2017";
    private const string Basic = "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic";
    private const string Ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
    private const string FacturXExtended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";

    public static FrenchInvoice15BusinessResult Check(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        try
        {
            var root = FrenchBoundedXml.Load(xml);
            XNamespace cii = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XNamespace udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";
            XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
            XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
            XElement[] profiles, adjustments;
            Func<XElement, XElement[]> indicators;
            XName amountName, reasonName, reasonCodeName;
            if (root.Name == cii + "CrossIndustryInvoice")
            {
                profiles = root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray();
                adjustments = root.Elements(cii + "SupplyChainTradeTransaction").Elements(ram + "IncludedSupplyChainTradeLineItem")
                    .Elements(ram + "SpecifiedLineTradeSettlement").Elements(ram + "SpecifiedTradeAllowanceCharge").Take(10001).ToArray();
                indicators = adjustment =>
                {
                    var containers = adjustment.Elements(ram + "ChargeIndicator").Take(2).ToArray();
                    return containers.Length == 1 ? containers[0].Elements(udt + "Indicator").Take(2).ToArray() : [];
                };
                amountName = ram + "ActualAmount"; reasonName = ram + "Reason"; reasonCodeName = ram + "ReasonCode";
            }
            else if (root.Name == XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") ||
                     root.Name == XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"))
            {
                profiles = root.Elements(cbc + "CustomizationID").Take(2).ToArray();
                var lineName = root.Name.LocalName == "Invoice" ? cac + "InvoiceLine" : cac + "CreditNoteLine";
                adjustments = root.Elements(lineName).Elements(cac + "AllowanceCharge").Take(10001).ToArray();
                indicators = adjustment => adjustment.Elements(cbc + "ChargeIndicator").Take(2).ToArray();
                amountName = cbc + "Amount"; reasonName = cbc + "AllowanceChargeReason"; reasonCodeName = cbc + "AllowanceChargeReasonCode";
            }
            else return Incomplete();
            if (profiles.Length != 1 || profiles[0].HasElements || adjustments.Length > 10000) return Incomplete();
            // Published 1.4 excludes BASIC-WL and BASIC from these line rules.
            if (root.Name == cii + "CrossIndustryInvoice" && profiles[0].Value is ("urn:factur-x.eu:1p0:basicwl" or Basic)) return new(true, []);
            if (profiles[0].Value is not (En16931 or Ctc or FacturXExtended)) return Incomplete();
            if ((profiles[0].Value is Basic or FacturXExtended) && root.Name != cii + "CrossIndustryInvoice") return Incomplete();
            var chargeReasonRule = profiles[0].Value switch
            {
                Ctc when root.Name == cii + "CrossIndustryInvoice" => "BR-FREXT-BR-44",
                FacturXExtended => "BR-FXEXT-BR-44",
                _ => "BR-44"
            };
            var issues = new List<Issue>();
            var complete = true;
            foreach (var adjustment in adjustments)
            {
                var flags = indicators(adjustment);
                if (flags.Length != 1 || flags[0].HasElements || flags[0].Value.Trim() is not ("true" or "false" or "1" or "0"))
                {
                    complete = false;
                    continue;
                }
                var charge = flags[0].Value.Trim() is "true" or "1";
                void Error(string rule, string message)
                {
                    var location = (IXmlLineInfo)adjustment;
                    issues.Add(new Issue("france-invoice-1.4", "error", message, rule)
                    {
                        Line = location.HasLineInfo() ? location.LineNumber : null,
                        Column = location.HasLineInfo() ? location.LinePosition : null
                    });
                }
                if (!adjustment.Elements(amountName).Any())
                    Error(charge ? "BR-43" : "BR-41", "A line adjustment requires an amount.");
                if (!adjustment.Elements(reasonName).Any() && !adjustment.Elements(reasonCodeName).Any())
                    Error(charge ? chargeReasonRule : "BR-42", "A line adjustment requires a reason or reason code.");
                if (issues.Count >= 1000)
                {
                    issues.Add(new Issue("france-invoice-1.4", "information", "Line adjustment diagnostics were truncated."));
                    return new(false, issues.AsReadOnly());
                }
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "A line adjustment indicator could not be identified unambiguously."));
            return new(complete, issues.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() =>
        new(false, [new Issue("france-invoice-1.4", "information", "Line adjustment requirements could not be checked for this invoice.")]);
}
