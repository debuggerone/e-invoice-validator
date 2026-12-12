using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.France;

/// <summary>Published 1.4 line-price allowance format and applicable UBL cardinality.</summary>
public static class FrenchInvoice14PriceAllowance
{
    private static readonly HashSet<string> AllowanceReasons = new(StringComparer.Ordinal)
        { "41", "42", "60", "62", "63", "64", "65", "66", "67", "68", "70", "71", "88", "95", "100", "102", "103", "104", "105" };
    private static readonly HashSet<string> ChargeReasons = new(
        "AA AAA AAC AAD AAE AAF AAH AAI AAS AAT AAV AAY AAZ ABA ABB ABC ABD ABF ABK ABL ABN ABR ABS ABT ABU ACF ACG ACH ACI ACJ ACK ACL ACM ACS ADC ADE ADJ ADK ADL ADM ADN ADO ADP ADQ ADR ADT ADW ADY ADZ AEA AEB AEC AED AEF AEH AEI AEJ AEK AEL AEM AEN AEO AEP AES AET AEU AEV AEW AEX AEY AEZ AJ AU CA CAB CAD CAE CAF CAI CAJ CAK CAL CAM CAN CAO CAP CAQ CAR CAS CAT CAU CAV CAW CAX CAY CAZ CD CG CS CT DAB DAD DAC DAF DAG DAH DAI DAJ DAK DAL DAM DAN DAO DAP DAQ DL EG EP ER FAA FAB FAC FC FH FI GAA HAA HD HH IAA IAB ID IF IR IS KO L1 LA LAA LAB LF MAE MI ML NAA OA PA PAA PC PL PRV RAB RAC RAD RAF RE RF RH RV SA SAA SAD SAE SAI SG SH SM SU TAB TAC TT TV V1 V2 WH XAA YY ZZZ".Split(' '), StringComparer.Ordinal);
    // The published UBL EXTENDED-CTC-FR 5153 list is narrower than
    // the Factur-X EXTENDED code database below.
    private static readonly HashSet<string> CtcTaxReasons = new(
        "AAA AAB AAC AAD AAE AAF AAG AAH AAI AAJ AAK AAL AAM AAO AAP ADD BOL CAP CAR COC CST CUD CVD ENV EXC EXP FET FRE GCN GST ILL IMP IND LAC LCN LDP LOC LST MCA MCD OTH PDB PDC PRF SCN SSS STT SUP SUR SWT TAC TOT TOX TTA VAD".Split(' '), StringComparer.Ordinal);
    private static readonly HashSet<string> FacturXTaxReasons = new(StringComparer.Ordinal)
        { "AAA", "AAB", "AAC", "AAD", "AAE", "AAF", "AAG", "AAH", "AAI", "AAJ", "AAK", "AAL", "AAM", "AAO", "AAP", "ADD", "BOL", "CAP", "CAR", "COC", "CST", "CUD", "CVD", "ENV", "EXC", "EXP", "FET", "FRE", "GCN", "GST", "ILL", "IMP", "IND", "LAC", "LCN", "LDP", "LOC", "LST", "MCA", "MCD", "OTH", "PDB", "PDC", "PRF", "SCN", "SSS", "STT", "SUP", "SUR", "SWT", "TAC", "TOT", "TOX", "TTA", "VAD", "VAT" };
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
            var isCii = root.Name == cii + "CrossIndustryInvoice";
            if (!isCii && root.Name != XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2") && root.Name != XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")) return Incomplete();
            var profiles = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "GuidelineSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "CustomizationID").Take(2).ToArray();
            if (profiles.Length != 1 || profiles[0].HasElements) return Incomplete();
            const string en = "urn:cen.eu:en16931:2017";
            const string ctc = "urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr";
            const string extended = "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended";
            const string basicWl = "urn:factur-x.eu:1p0:basicwl";
            if (profiles[0].Value is not (en or ctc) && !(isCii && profiles[0].Value is (extended or basicWl))) return Incomplete();
            var process = isCii ? root.Elements(cii + "ExchangedDocumentContext").Elements(ram + "BusinessProcessSpecifiedDocumentContextParameter").Elements(ram + "ID").Take(2).ToArray() : root.Elements(cbc + "ProfileID").Take(2).ToArray();
            bool? bidirectional = process.Length > 1 || process.Any(p => p.HasElements) ? null : process.Length == 0 ? false : process[0].Value.Trim(' ', '\t', '\r', '\n') is "S9" or "B9" or "M9";
            XElement[] lines;
            if (isCii)
            {
                var tx = root.Elements(cii + "SupplyChainTradeTransaction").Take(2).ToArray();
                if (tx.Length != 1) return Incomplete();
                lines = tx[0].Elements(ram + "IncludedSupplyChainTradeLineItem").Take(10001).ToArray();
            }
            else lines = root.Elements(cac + (root.Name.LocalName == "Invoice" ? "InvoiceLine" : "CreditNoteLine")).Take(10001).ToArray();
            if (lines.Length > 10000) return Incomplete();
            var issues = new List<Issue>();
            var complete = true;
            foreach (var line in lines)
            {
                var adjustments = (isCii ? line.Elements(ram + "SpecifiedLineTradeAgreement").Elements(ram + "GrossPriceProductTradePrice").Elements(ram + "AppliedTradeAllowanceCharge") : line.Elements(cac + "Price").Elements(cac + "AllowanceCharge")).Take(10001).ToArray();
                if (adjustments.Length > 10000) { complete = false; continue; }
                var amountCount = 0;
                foreach (var adjustment in adjustments.Take(10000))
                {
                    var amounts = adjustment.Elements(isCii ? ram + "ActualAmount" : cbc + "Amount").Take(10001).ToArray();
                    if (amounts.Length > 10000) { complete = false; continue; }
                    amountCount += amounts.Length;
                    var flags = adjustment.Elements(isCii ? ram + "ChargeIndicator" : cbc + "ChargeIndicator").Take(10001).ToArray();
                    if (flags.Length > 10000) { complete = false; continue; }
                    var indicators = isCii ? flags.Elements(udt + "Indicator").Take(10001).ToArray() : flags;
                    if (indicators.Length > 10000 || indicators.Any(i => i.HasElements)) complete = false;
                    var hasFalse = indicators.Any(i => !i.HasElements && i.Value == "false");
                    var hasTrue = indicators.Any(i => !i.HasElements && i.Value == "true");
                    if (isCii && profiles[0].Value == extended)
                    {
                        // These source assertions are selected only by the exact
                        // indicator literals; absent or ambiguous types stay unknown.
                        if (hasFalse)
                        {
                            if (flags.Length != 1) Add("FX-SCH-A-000530", "A typed price allowance requires one charge indicator.");
                            if (amounts.Length != 1) Add("FX-SCH-A-000531", "A typed price allowance requires one actual amount.");
                        }
                        if (hasTrue)
                        {
                            if (flags.Length != 1) Add("FX-SCH-A-001034", "A typed price charge requires one charge indicator.");
                            if (amounts.Length != 1) Add("FX-SCH-A-001035", "A typed price charge requires one actual amount.");
                        }
                        // The schema accepts all four xs:boolean spellings.
                        // The FX assertions above select literal true/false only;
                        // do not extend their reason-list rules to 0/1.
                        var validBoolean = flags.Length == 1 && indicators.Length == 1 &&
                            flags[0].Elements().Count() == 1 &&
                            !flags[0].Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)) &&
                            !indicators[0].HasElements && indicators[0].Value.Trim(' ', '\t', '\r', '\n') is "true" or "false" or "1" or "0";
                        if (!validBoolean || amounts.Length != 1) complete = false;
                    }
                    var isCharge = indicators.Any(i => !i.HasElements && i.Value.Trim(' ', '\t', '\r', '\n') is "true" or "1");
                    var isAllowance = indicators.Any(i => !i.HasElements && i.Value.Trim(' ', '\t', '\r', '\n') is "false" or "0");
                    var reasons = adjustment.Elements(isCii ? ram + "ReasonCode" : cbc + "AllowanceChargeReasonCode").Take(10001).ToArray();
                    if (reasons.Length > 10000) complete = false;
                    foreach (var reason in reasons.Take(10000))
                    {
                        if (reason.HasElements) { complete = false; continue; }
                        var text = reason.Value;
                        if (isCii && profiles[0].Value == extended && hasFalse && text.Length != 0 && !AllowanceReasons.Contains(text))
                            Add("FX-SCH-A-001033", "The typed price allowance reason is outside the Factur-X code list.");
                        if (isCii && profiles[0].Value == extended && hasTrue && (string?)reason.Attribute("listID") == "5153" && text.Length != 0 && !FacturXTaxReasons.Contains(text))
                            Add("FX-SCH-A-001036", "The typed price charge tax reason is outside the Factur-X code list.");
                        if (!isCii && isCharge && profiles[0].Value is en or ctc)
                        {
                            var code = text.Trim(' ', '\t', '\r', '\n');
                            var list = (string?)reason.Attribute("listID");
                            if (profiles[0].Value == en && !ChargeReasons.Contains(code))
                                Add("BR-CL-20", "The price charge reason is outside the published code list.");
                            else if (profiles[0].Value == ctc)
                            {
                                if ((list is null or "7161") && !ChargeReasons.Contains(code))
                                    Add("BR-FREXT-CL-20", "The price charge reason is outside the published 7161 list.");
                                if (list == "5153" && !CtcTaxReasons.Contains(code))
                                    Add("BR-FREXT-CL-20-TAX", "The price charge tax reason is outside the published 5153 list.");
                                if (list is { Length: > 0 } && list.Trim(' ', '\t', '\r', '\n') is not ("7161" or "5153"))
                                    Add("BR-FREXT-CL-20-LISTID", "The price charge reason list identifier is not supported.");
                            }
                        }
                        if (isAllowance && (isCii ? profiles[0].Value == ctc : profiles[0].Value is en or ctc))
                        {
                            var code = text.Trim(' ', '\t', '\r', '\n');
                            if (!AllowanceReasons.Contains(code)) Add(isCii ? "BR-FREXT-CL-19-GP" : "BR-CL-19", "The price allowance reason is outside the published code list.");
                        }
                    }
                    if (isCii && amounts.Length > 1) complete = false;
                    foreach (var amount in amounts.Take(10000))
                    {
                        if (amount.HasElements) { complete = false; continue; }
                        var text = amount.Value.Trim(' ', '\t', '\r', '\n');
                        // The UBL stylesheet ignores an empty optional amount;
                        // it cannot establish a meaningful supplied allowance.
                        if (!isCii && text.Length == 0) { complete = false; continue; }
                        var unsigned = FrenchInvoice14GrossPrice.ValidFrenchFormat(text, false);
                        var signed = FrenchInvoice14GrossPrice.ValidFrenchFormat(text, true);
                        if (!signed || (!unsigned && bidirectional == false)) Add("BR-FR-DEC-03_BT-147", "The line-price adjustment has an invalid French 1.4 format.");
                        else if (!unsigned && bidirectional is null) complete = false;
                    }
                }
                // UBL-SR-37 is disabled in EXTENDED-CTC-FR; retain its
                // published EN16931-only cardinality and independent findings.
                if (!isCii && profiles[0].Value == en && amountCount > 1) Add("UBL-SR-37", "An EN16931 invoice line permits at most one price discount amount.");
            }
            if (!complete) issues.Add(new Issue("france-invoice-1.4", "information", "Some line-price adjustments or billing context are ambiguous."));
            return new(complete, issues.AsReadOnly());
            void Add(string rule, string message)
            {
                if (issues.Count >= 999) { complete = false; return; }
                issues.Add(new Issue("france-invoice-1.4", "error", message, rule));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException) { return Incomplete(); }
    }

    private static FrenchInvoice15BusinessResult Incomplete() => new(false, [new Issue("france-invoice-1.4", "information", "Line-price allowances could not be assessed unambiguously.")]);
}
