// Exercises Chorus Pro field boundaries and the directory facts needed to decide routing.
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLtsChorusCases
{
    private const string BuyerSiret = "12345678900001";

    internal static void Run(Action<bool, string> check)
    {
        FieldLimits(check);
        ContactsAndLines(check);
        DirectoryAndIdentifiers(check);
    }

    private static void FieldLimits(Action<bool, string> check)
    {
        var fields = new (string Rule, int Limit, Func<string, string> Ubl, Func<string, string> Cii)[]
        {
            ("BR-FR-CPRO-29", 1024,
                s => $"<cac:TaxTotal><cac:TaxSubtotal><cac:TaxCategory><cbc:TaxExemptionReason>{s}</cbc:TaxExemptionReason></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>",
                s => $"<a:ApplicableHeaderTradeSettlement><a:ApplicableTradeTax><a:ExemptionReason>{s}</a:ExemptionReason></a:ApplicableTradeTax></a:ApplicableHeaderTradeSettlement>"),
            ("BR-FR-CPRO-31", 1024,
                s => $"<cac:InvoiceLine><cac:Item><cbc:Description>{s}</cbc:Description></cac:Item></cac:InvoiceLine>",
                s => CiiLine($"<a:SpecifiedTradeProduct><a:Description>{s}</a:Description></a:SpecifiedTradeProduct>")),
            ("BR-FR-CPRO-32", 400,
                s => Seller($"<cac:PostalAddress><cbc:StreetName>{s}</cbc:StreetName></cac:PostalAddress>"),
                s => CiiParty("Seller", $"<a:PostalTradeAddress><a:LineOne>{s}</a:LineOne></a:PostalTradeAddress>")),
            ("BR-FR-CPRO-33", 400,
                s => Seller($"<cac:PostalAddress><cbc:CityName>{s}</cbc:CityName></cac:PostalAddress>"),
                s => CiiParty("Seller", $"<a:PostalTradeAddress><a:CityName>{s}</a:CityName></a:PostalTradeAddress>")),
            ("BR-FR-CPRO-34", 99,
                s => Buyer($"<cac:PartyName><cbc:Name>{s}</cbc:Name></cac:PartyName>"),
                s => CiiParty("Buyer", TradeName(s))),
            ("BR-FR-CPRO-36", 99,
                s => Seller($"<cac:PartyName><cbc:Name>{s}</cbc:Name></cac:PartyName>"),
                s => CiiParty("Seller", TradeName(s))),
            ("BR-FR-CPRO-37", 99,
                s => $"<cac:PayeeParty><cac:PartyName><cbc:Name>{s}</cbc:Name></cac:PartyName></cac:PayeeParty>",
                s => $"<a:ApplicableHeaderTradeSettlement><a:PayeeTradeParty><a:Name>{s}</a:Name></a:PayeeTradeParty></a:ApplicableHeaderTradeSettlement>"),
            ("BR-FR-CPRO-38", 20, Delivery,
                s => $"<a:ApplicableHeaderTradeDelivery>{ShipTo(s)}</a:ApplicableHeaderTradeDelivery>"),
            ("BR-FR-CPRO-40", 20,
                s => $"<cac:InvoiceLine>{Delivery(s)}</cac:InvoiceLine>",
                s => CiiLine($"<a:SpecifiedLineTradeDelivery>{ShipTo(s)}</a:SpecifiedLineTradeDelivery>")),
            ("BR-FR-CPRO-44", 99,
                s => Buyer($"<cac:PartyLegalEntity><cbc:RegistrationName>{s}</cbc:RegistrationName></cac:PartyLegalEntity>"),
                s => CiiParty("Buyer", $"<a:Name>{s}</a:Name>"))
        };

        foreach (var (rule, limit, ubl, cii) in fields)
        {
            // The final Unicode scalar consumes two UTF-16 code units.
            var boundary = new string('x', limit - 1) + "\U0001F4E6";
            foreach (var over in new[] { false, true })
            {
                var value = over ? boundary + "x" : boundary;
                Expect(check, Ubl(ubl(value)), rule, over, $"UBL length {limit + (over ? 1 : 0)}");
                Expect(check, Cii(cii(value)), rule, over, $"CII length {limit + (over ? 1 : 0)}");
            }
        }

        foreach (var length in new[] { 1024, 1025 })
        {
            var note = new string('n', length);
            Expect(check, Ubl($"<cbc:Note>#AAI#{note}</cbc:Note>"), "BR-FR-CPRO-42", length > 1024,
                $"UBL note length {length} excluding subject");
            Expect(check, Cii("", $"<a:IncludedNote><a:Content>{note}</a:Content></a:IncludedNote>"),
                "BR-FR-CPRO-42", length > 1024, $"CII note length {length}");
        }
    }

    private static void ContactsAndLines(Action<bool, string> check)
    {
        foreach (var (rule, role) in new[] { ("BR-FR-CPRO-26", "Seller"), ("BR-FR-CPRO-27", "Buyer"), ("BR-FR-CPRO-28", "SalesAgent") })
        {
            foreach (var duplicate in new[] { false, true })
            {
                var contacts = duplicate ? "<cac:Contact/><cac:Contact/>" : "<cac:Contact/>";
                var party = role switch
                {
                    "Seller" => Seller(contacts),
                    "Buyer" => Buyer(contacts),
                    _ => Seller($"<cac:AgentParty>{contacts}</cac:AgentParty>")
                };
                Expect(check, Ubl(party), rule, duplicate, $"UBL {role} duplicate contacts = {duplicate}");
                var cii = duplicate ? "<a:DefinedTradeContact/><a:DefinedTradeContact/>" : "<a:DefinedTradeContact/>";
                Expect(check, Cii(CiiParty(role, cii)), rule, duplicate, $"CII {role} duplicate contacts = {duplicate}");
            }
        }

        foreach (var grouped in new[] { false, true })
        {
            var parent = grouped ? "<a:ParentLineID>1</a:ParentLineID>" : "";
            Expect(check, Cii(CiiLine($"<a:AssociatedDocumentLineDocument>{parent}</a:AssociatedDocumentLineDocument>")),
                "BR-FR-CPRO-52", grouped, $"CII parent line present = {grouped}");
            var reference = grouped ? "INV-1" : "OTHER";
            var line = $"""
                <cac:InvoiceLine><cac:BillingReference>
                  <cac:InvoiceDocumentReference><cbc:ID>{reference}</cbc:ID></cac:InvoiceDocumentReference>
                  <cac:BillingReferenceLine><cbc:ID>1</cbc:ID></cac:BillingReferenceLine>
                </cac:BillingReference></cac:InvoiceLine>
                """;
            Expect(check, Ubl(line), "BR-FR-CPRO-52", grouped, $"UBL self-referencing line = {grouped}");
        }
    }

    private static void DirectoryAndIdentifiers(Action<bool, string> check)
    {
        var directory = new FrenchChorusDirectoryEvidence(BuyerSiret, false, false, true, new HashSet<string> { "ACCOUNTS" });
        var buyer = Identifier("0009", BuyerSiret);
        var order = "<cac:OrderReference><cbc:ID>PO-1</cbc:ID></cac:OrderReference>";
        var service = Identifier("0224", "ACCOUNTS");
        Expect(check, Ubl(Buyer(buyer)), "BR-FR-CPRO-13", true, "missing both routing alternatives", directory);
        Expect(check, Ubl(Buyer(buyer + service)), "BR-FR-CPRO-13", false, "service code only", directory);
        Expect(check, Ubl(order + Buyer(buyer)), "BR-FR-CPRO-13", false, "purchase order only", directory);
        var required = directory with { RequiresPurchaseOrder = true, RequiresServiceCode = true };
        var duplicate = FrenchChorusPro15Supplement.Check(Ubl(order + order + Buyer(buyer)), true, null, required);
        check(!duplicate.Complete && duplicate.Issues.Any(i => i.Severity == "information" && i.Message.Contains("purchase order")) &&
            duplicate.Issues.Any(i => i.Rule == "BR-FR-CPRO-11") && !duplicate.Issues.Any(i => i.Rule == "BR-FR-CPRO-12"),
            "Ambiguous orders leave the independent mandatory service finding intact");
        Expect(check, Ubl(order + Buyer(buyer + service)), "BR-FR-CPRO-11", true, "ordinal service identity",
            required with { AllowedServiceCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "accounts" } });
        var malformed = FrenchChorusPro15Supplement.Check(Ubl(Buyer(Identifier("0009", "INVALID"))), true, null,
            required with { BuyerSiret = "INVALID" });
        check(!malformed.Complete && malformed.Issues.Any(i => i.Rule == "BR-FR-CPRO-10") &&
            !malformed.Issues.Any(i => i.Rule is "BR-FR-CPRO-11" or "BR-FR-CPRO-12" or "BR-FR-CPRO-13"),
            "Malformed SIRET cannot bind directory requirements even if the supplied key matches");
        var stale = FrenchChorusPro15Supplement.Check(Ubl(Buyer(buyer)), true, null,
            directory with { BuyerSiret = "12345678900002" });
        check(!stale.Complete && !stale.Issues.Any(i => i.Rule == "BR-FR-CPRO-13"),
            "Directory obligations from another SIRET cannot reject the invoice");

        foreach (var length in new[] { 8, 9, 10, 11 })
        {
            var id = new string('1', length);
            var seller = Seller(Identifier("0229", id));
            foreach (var matched in new[] { true, false })
            {
                var evidence = directory with { SellerIdentifierRegistryMatches = new Dictionary<string, bool> { ["0229:" + id] = matched } };
                Expect(check, Ubl(seller), "BR-FR-CPRO-07", length is < 9 or > 10 || !matched,
                    $"TAHITI length {length}, registry match = {matched}", evidence);
            }
        }

        foreach (var siret in new[] { "98765432100001", BuyerSiret, "11000201100044" })
        {
            var legal = $"<cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">{siret[..9]}</cbc:CompanyID></cac:PartyLegalEntity>";
            var agent = Seller($"<cac:AgentParty>{Identifier("0009", siret)}{legal}</cac:AgentParty>");
            var input = Ubl("<cbc:ProfileID>S3</cbc:ProfileID>" + agent + Buyer(buyer));
            Expect(check, input, "BR-FR-CPRO-18", false, $"matching agent registration {siret}");
            Expect(check, input, "BR-FR-CPRO-45", siret == BuyerSiret, $"agent and buyer identity {siret}");
            Expect(check, input, "BR-FR-CPRO-46", siret == "11000201100044", $"government agent identity {siret}");
        }
        var mismatch = Seller($"<cac:AgentParty>{Identifier("0009", BuyerSiret)}<cac:PartyLegalEntity><cbc:CompanyID schemeID=\"0002\">987654321</cbc:CompanyID></cac:PartyLegalEntity></cac:AgentParty>");
        Expect(check, Ubl(mismatch), "BR-FR-CPRO-18", true, "agent SIRET has a different SIREN");
    }

    // These are partial XML inputs for focused checks. The missing endpoint also proves the
    // supplement ran and prevents a parser failure from passing a positive boundary case.
    private static void Expect(Action<bool, string> check, byte[] input, string rule, bool rejects, string scenario,
        FrenchChorusDirectoryEvidence? directory = null)
    {
        var result = FrenchChorusPro15Supplement.Check(input, true, null, directory);
        bool Error(string id) => result.Issues.Any(i => i.Rule == id && i.Severity == "error");
        check(Error("BR-FR-CPRO-54") && Error(rule) == rejects, $"{rule} {scenario}");
    }

    private static byte[] Ubl(string body) => Encoding.UTF8.GetBytes($"""
        <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
                 xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                 xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
          <cbc:ID>INV-1</cbc:ID><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>{body}
        </Invoice>
        """);

    private static byte[] Cii(string body, string note = "") => Encoding.UTF8.GetBytes($"""
        <r:CrossIndustryInvoice xmlns:r="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
                               xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100">
          <r:ExchangedDocument><a:TypeCode>380</a:TypeCode>{note}</r:ExchangedDocument>
          <r:SupplyChainTradeTransaction>{body}</r:SupplyChainTradeTransaction>
        </r:CrossIndustryInvoice>
        """);

    private static string Identifier(string scheme, string id) =>
        $"<cac:PartyIdentification><cbc:ID schemeID=\"{scheme}\">{id}</cbc:ID></cac:PartyIdentification>";
    private static string Seller(string value) => $"<cac:AccountingSupplierParty><cac:Party>{value}</cac:Party></cac:AccountingSupplierParty>";
    private static string Buyer(string value) => $"<cac:AccountingCustomerParty><cac:Party>{value}</cac:Party></cac:AccountingCustomerParty>";
    private static string Delivery(string value) => $"<cac:Delivery><cac:DeliveryLocation><cbc:ID>{value}</cbc:ID></cac:DeliveryLocation></cac:Delivery>";
    private static string CiiParty(string role, string value) =>
        $"<a:ApplicableHeaderTradeAgreement><a:{role}TradeParty>{value}</a:{role}TradeParty></a:ApplicableHeaderTradeAgreement>";
    private static string CiiLine(string value) => $"<a:IncludedSupplyChainTradeLineItem>{value}</a:IncludedSupplyChainTradeLineItem>";
    private static string TradeName(string value) => $"<a:SpecifiedLegalOrganization><a:TradingBusinessName>{value}</a:TradingBusinessName></a:SpecifiedLegalOrganization>";
    private static string ShipTo(string value) => $"<a:ShipToTradeParty><a:GlobalID>{value}</a:GlobalID></a:ShipToTradeParty>";
}
