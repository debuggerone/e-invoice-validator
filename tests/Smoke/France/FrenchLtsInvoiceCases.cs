// Exercises French invoice rules at the boundaries between syntax, business evidence and intake policy.
using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

internal static class FrenchLtsInvoiceCases
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var syntax in new[] { "Invoice", "CreditNote" })
        {
            Identity(check, syntax);
            Directory(check, syntax);
            Routing(check, syntax);
            PriorReferences(check, syntax);
            AttachmentReferences(check, syntax);
            Cardinality(check, syntax);
        }
        CiiEvidence(check);
        Notes(check);
        Intake(check);
    }

    private static byte[] Ubl(string syntax, string body) => Encoding.UTF8.GetBytes($"""
        <{syntax} xmlns="urn:oasis:names:specification:ubl:schema:xsd:{syntax}-2"
            xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
            xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
            {body}
        </{syntax}>
        """);

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool Error(FrenchInvoice15BusinessResult result, string rule) =>
        result.Issues.Any(i => i.Rule == rule && i.Severity == "error");

    private static void Identity(Action<bool, string> check, string syntax)
    {
        var type = syntax == "Invoice" ? "380" : "381";
        FrenchInvoice15BusinessResult Read(string id, string date, string code, string extra = "") =>
            FrenchInvoice15IdentitySupplement.Check(Ubl(syntax, $"""
                <cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>
                <cbc:ProfileID>B1</cbc:ProfileID>
                <cbc:ID>{id}</cbc:ID>{extra}
                <cbc:IssueDate>{date}</cbc:IssueDate>
                <cbc:{syntax}TypeCode>{code}</cbc:{syntax}TypeCode>
                <cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>
                """));

        var longest = new string('A', 30) + "-+_/1";
        foreach (var date in new[] { "2000-02-29", "2099-12-31" })
        {
            var valid = Read(longest, date, type);
            check(valid.Complete && valid.Issues.Count == 0,
                $"French {syntax} accepts a 35-character identifier and issue date {date}");
        }
        var invalid = Read(longest + "!", "1999-12-31", "999");
        foreach (var rule in new[] { "BR-FR-01", "BR-FR-02", "BR-FR-03", "BR-FR-04" })
            check(invalid.Complete && Error(invalid, rule), $"French {syntax} reports simultaneous identity violation {rule}");

        var ambiguous = Read("A", "2100-01-01", "999", "<cbc:ID>B</cbc:ID>");
        check(!ambiguous.Complete && Error(ambiguous, "BR-FR-03") && Error(ambiguous, "BR-FR-04"),
            $"French {syntax} preserves date and document type errors with duplicate identifiers");
    }

    private static string Party(string role, string siren, string endpoint) => $"""
        <cac:Accounting{role}Party>
            <cac:Party>
                <cbc:EndpointID schemeID="0225">{endpoint}</cbc:EndpointID>
                <cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">{siren}</cbc:CompanyID></cac:PartyLegalEntity>
            </cac:Party>
        </cac:Accounting{role}Party>
        """;

    private static void Directory(Action<bool, string> check, string syntax)
    {
        const string seller = "123456789";
        const string buyer = "987654321";
        var supplier = Party("Supplier", seller, seller);
        var customer = Party("Customer", buyer, buyer);
        var xml = Ubl(syntax, supplier + customer);
        foreach (var (isSeller, id, other, rule) in new[]
                 { (true, seller, buyer, "BR-FR-10"), (false, buyer, seller, "BR-FR-11") })
        {
            var fact = new FrenchInvoice15DirectoryEvidence(Hash(xml), id, true);
            FrenchInvoice15BusinessResult Assess(FrenchInvoice15DirectoryEvidence evidence) =>
                FrenchInvoice15DirectorySupplement.CheckWithEvidence(xml, evidence, isSeller, true);

            var registered = Assess(fact);
            check(registered.Complete && registered.Issues.Count == 0, $"{syntax} {rule} accepts an active matching SIREN");
            var inactive = Assess(fact with { IsActive = false });
            check(inactive.Complete && Error(inactive, rule), $"{syntax} {rule} rejects an inactive SIREN");
            var swapped = Assess(fact with { Siren = other, IsActive = false });
            check(!swapped.Complete && !Error(swapped, rule), $"{syntax} {rule} never applies the other party's inactive status");
            var stale = Assess(fact with { InputSha256 = Hash(Ubl(syntax, supplier)), IsActive = false });
            check(!stale.Complete && !Error(stale, rule), $"{syntax} {rule} rejects directory evidence from a different invoice");
        }

        var repeated = FrenchInvoice15DirectorySupplement.Check(Ubl(syntax, supplier + supplier + customer), true, false, true);
        check(!repeated.Complete && Error(repeated, "BR-FR-11") && !Error(repeated, "BR-FR-10"),
            $"{syntax} ambiguous sellers preserve independent buyer registration findings");
    }

    private static void Routing(Action<bool, string> check, string syntax)
    {
        foreach (var selfBilled in new[] { false, true })
        {
            var type = syntax == "Invoice" ? (selfBilled ? "389" : "380") : (selfBilled ? "261" : "381");
            var rule = selfBilled ? "BR-FR-22" : "BR-FR-21";
            FrenchInvoice15BusinessResult Assess(string seller, string buyer) =>
                FrenchInvoice15RoutingSupplement.Check(Ubl(syntax, $"<cbc:{syntax}TypeCode>{type}</cbc:{syntax}TypeCode>" +
                    Party("Supplier", "123456789", seller) + Party("Customer", "987654321", buyer)), true);

            var correct = Assess("123456789_A", "987654321_B");
            check(correct.Complete && correct.Issues.Count == 0, $"{syntax} {rule} accepts the routed party's SIREN prefix");
            var wrong = Assess("987654321_B", "123456789_A");
            check(wrong.Complete && Error(wrong, rule) && wrong.Issues.Count == 1,
                $"{syntax} {rule} detects endpoints exchanged between parties for type {type}");
        }
    }

    private static void PriorReferences(Action<bool, string> check, string syntax)
    {
        const string profile = "<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID>";
        static string Reference(string ids) =>
            $"<cac:BillingReference><cac:InvoiceDocumentReference>{ids}</cac:InvoiceDocumentReference></cac:BillingReference>";
        const string id = "<cbc:ID>PRIOR-1</cbc:ID>";
        var valid = FrenchInvoice15PriorReferenceSupplement.Check(Ubl(syntax, profile + Reference(id)));
        check(valid.Complete && valid.Issues.Count == 0, $"{syntax} BR-55 accepts the previous invoice number");
        var mixed = FrenchInvoice15PriorReferenceSupplement.Check(Ubl(syntax,
            profile + Reference(id + id) + Reference("<cbc:ID> </cbc:ID>") + Reference(id)));
        check(!mixed.Complete && mixed.Issues.Count(i => i.Rule == "BR-55" && i.Severity == "error") == 1,
            $"{syntax} BR-55 retains one blank prior reference alongside ambiguous and valid references");
    }

    private static void AttachmentReferences(Action<bool, string> check, string syntax)
    {
        static string Reference(string type, string description) => $"""
            <cac:AdditionalDocumentReference>
                <cbc:ID>DOC-{type}</cbc:ID><cbc:DocumentTypeCode>{type}</cbc:DocumentTypeCode>
                <cbc:DocumentDescription>{description}</cbc:DocumentDescription>
            </cac:AdditionalDocumentReference>
            """;
        var known = Reference("916", "BON_COMMANDE");
        var attachments = FrenchAttachmentClassification.Extract(Ubl(syntax, Reference("130", "RIB") + known));
        check(attachments.Complete && attachments.Documents is
            [{ DocumentId: "DOC-916", Purpose: FrenchAttachmentPurpose.PurchaseOrder }],
            $"{syntax} BR-FR-17 excludes a non-supporting reference even when its description is recognised");
        var ambiguous = FrenchAttachmentClassification.Extract(Ubl(syntax, known + Reference("999", "RIB")));
        check(!ambiguous.Complete && ambiguous.Documents.Count == 0,
            $"{syntax} BR-FR-17 never returns a partial classification after an ambiguous document type");
    }

    private static void Cardinality(Action<bool, string> check, string syntax)
    {
        foreach (var (group, field, rule) in new[] {
            ("OrderReference", "ID", "AFNOR-CARDINALITY-BT-13"),
            ("TaxExchangeRate", "CalculationRate", "AFNOR-CARDINALITY-BT-167") })
        {
            var element = $"<cbc:{field}>1</cbc:{field}>";
            FrenchInvoice15BusinessResult Read(string content) => FrenchInvoice15CardinalitySupplement.Check(
                Ubl(syntax, $"<cac:{group}>{content}</cac:{group}>"));
            check(!Error(Read(element), rule) && Error(Read(""), rule) && Error(Read(element + element), rule),
                $"{syntax} {rule} requires exactly one {field} when {group} is present");
        }
    }

    private static void CiiEvidence(Action<bool, string> check)
    {
        const string content = "<ram:Content>Reviewed payment note</ram:Content>";
        static byte[] Invoice(string endpoint, string prior, string note) => Encoding.UTF8.GetBytes($"""
            <rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
                xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"
                xmlns:udt="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
                <rsm:ExchangedDocumentContext>
                    <ram:BusinessProcessSpecifiedDocumentContextParameter><ram:ID>B1</ram:ID></ram:BusinessProcessSpecifiedDocumentContextParameter>
                    <ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter>
                </rsm:ExchangedDocumentContext>
                <rsm:ExchangedDocument>
                    <ram:ID>SB-1</ram:ID><ram:TypeCode>389</ram:TypeCode>
                    <ram:IssueDateTime><udt:DateTimeString format="102">20000229</udt:DateTimeString></ram:IssueDateTime>
                    <ram:IncludedNote>{note}<ram:SubjectCode>PMT</ram:SubjectCode></ram:IncludedNote>
                </rsm:ExchangedDocument>
                <rsm:SupplyChainTradeTransaction>
                    <ram:ApplicableHeaderTradeAgreement>
                        <ram:SellerTradeParty>
                            <ram:SpecifiedLegalOrganization><ram:ID schemeID="0002">123456789</ram:ID></ram:SpecifiedLegalOrganization>
                            <ram:URIUniversalCommunication><ram:URIID schemeID="0225">{endpoint}</ram:URIID></ram:URIUniversalCommunication>
                        </ram:SellerTradeParty>
                    </ram:ApplicableHeaderTradeAgreement>
                    <ram:ApplicableHeaderTradeSettlement>
                        <ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode>
                        <ram:InvoiceReferencedDocument><ram:IssuerAssignedID>{prior}</ram:IssuerAssignedID></ram:InvoiceReferencedDocument>
                    </ram:ApplicableHeaderTradeSettlement>
                </rsm:SupplyChainTradeTransaction>
            </rsm:CrossIndustryInvoice>
            """);

        var xml = Invoice("123456789_A", "INV-1", content);
        var changed = Invoice("987654321_B", "", content + content);
        var fact = new FrenchInvoice15DirectoryEvidence(Hash(xml), "123456789", false);
        var identity = FrenchInvoice15IdentitySupplement.Check(xml);
        check(identity.Complete && identity.Issues.Count == 0, "CII recognises self-billing with a format 102 leap day");
        var inactive = FrenchInvoice15DirectorySupplement.CheckWithEvidence(xml, fact, true, true);
        check(inactive.Complete && Error(inactive, "BR-FR-10"), "CII BR-FR-10 rejects an inactive self-billing seller");
        var stale = FrenchInvoice15DirectorySupplement.CheckWithEvidence(changed, fact, true, true);
        check(!stale.Complete && !Error(stale, "BR-FR-10"), "CII BR-FR-10 invalidates registration evidence after an endpoint change");
        var route = FrenchInvoice15RoutingSupplement.Check(xml, true);
        check(route.Complete && route.Issues.Count == 0 && Error(FrenchInvoice15RoutingSupplement.Check(changed, true), "BR-FR-22"),
            "CII BR-FR-22 binds the self-billing routing address to the seller");
        var reference = FrenchInvoice15PriorReferenceSupplement.Check(xml);
        check(reference.Complete && reference.Issues.Count == 0 && Error(FrenchInvoice15PriorReferenceSupplement.Check(changed), "BR-55"),
            "CII BR-55 checks the preceding invoice number in the header settlement");
        const string rule = "AFNOR-CARDINALITY-BT-22";
        check(!Error(FrenchInvoice15CardinalitySupplement.Check(xml), rule) &&
            Error(FrenchInvoice15CardinalitySupplement.Check(changed), rule), "CII BT-22 requires one content element per header note");
    }

    private static void Notes(Action<bool, string> check)
    {
        string[] subjects = ["PMT", "PMD", "AAB"];
        var xml = Ubl("Invoice", string.Concat(subjects.Select(s => $"<cbc:Note>#{s}#Reviewed text</cbc:Note>")));
        var approved = subjects.ToDictionary(s => s, _ => true);
        var evidence = new FrenchInvoice15NoteContentEvidence(Hash(xml), approved);
        var valid = FrenchInvoice15NotesSupplement.CheckRequiredContentWithEvidence(xml, evidence);
        check(valid.Complete && valid.Issues.Count == 0, "BR-FR-05 accepts reviewed content for all mandatory notes");
        foreach (var rejected in subjects)
        {
            var decisions = subjects.ToDictionary(s => s, s => s != rejected);
            var result = FrenchInvoice15NotesSupplement.CheckRequiredContentWithEvidence(xml, evidence with { BySubject = decisions });
            check(result.Complete && Error(result, "BR-FR-05") && result.Issues.Count == 1,
                $"BR-FR-05 reports an independently rejected {rejected} note");
        }

        foreach (var code in new[] { "ABL", "AAI" })
        {
            var legal = Ubl("CreditNote", $"<cbc:Note>#{code}#Legal mention</cbc:Note>");
            var fact = new FrenchNoteMeaning15Evidence(Hash(legal), new Dictionary<int, FrenchNoteMeaning> { [0] = FrenchNoteMeaning.LegalInformation });
            var result = FrenchNoteMeaning15.CheckInvoiceXmlWithEvidence(legal, fact);
            check(result.Complete && result.Issues.Any(i => i.Rule == "BR-FR-07" && i.Severity == "error") == (code != "ABL"),
                $"BR-FR-07 verifies subject {code} against reviewed legal information on a credit note");
        }
    }

    private static void Intake(Action<bool, string> check)
    {
        const long capacity = 100_000_000;
        foreach (var (attachment, available, outcome) in new[] {
            (1L, capacity - 1, FrenchInvoiceIntakeOutcome.WithinCapacity),
            (2L, capacity - 1, FrenchInvoiceIntakeOutcome.InsufficientCapacity),
            (2L, capacity, FrenchInvoiceIntakeOutcome.WithinCapacity),
            (3L, long.MaxValue, FrenchInvoiceIntakeOutcome.AboveFrenchThreshold) })
            check(FrenchInvoiceIntakePolicy.Assess(capacity - 2, attachment, available) == outcome,
                $"BR-FR-19 accounts for {attachment} external bytes at capacity {available}");
    }
}
