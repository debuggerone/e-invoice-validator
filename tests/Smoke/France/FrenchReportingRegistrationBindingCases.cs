using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchReportingRegistrationBindingCases
{
    internal static void Run(Action<bool, string> check)
    {
        const string report = """<Report><ReportDocument><Issuer><Id schemeId="0002">123456789</Id><RoleCode>SE</RoleCode></Issuer></ReportDocument><TransactionsReport><Invoice><Seller><CompanyId schemeId="0002">123456789</CompanyId></Seller><Buyer><CompanyId schemeId="0227">USBuyer</CompanyId></Buyer></Invoice><Transactions><CategoryCode>TLB1</CategoryCode></Transactions></TransactionsReport></Report>""";
        var xml = Encoding.UTF8.GetBytes(report);
        var hash = Convert.ToHexString(SHA256.HashData(xml));
        var seller = new FrenchReportingRegistrationParty(true, false) { AssessedSiren = "123456789" };
        var invoice = new FrenchReportingRegistrationContext(new(true, true) { AssessedSiren = "123456789" }, new(true, null));
        var aggregate = new FrenchReportingRegistrationContext(seller, null, true)
        { AggregateSellerBinding = new("issuer") };
        FrenchReporting15Result Assess(byte[] data, FrenchReportingRegistrationContext invoiceFacts, FrenchReportingRegistrationContext aggregateFacts,
            string? digest = null, int? extraIndex = null)
        {
            var groups = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = invoiceFacts, [1] = aggregateFacts };
            if (extraIndex is int index) groups[index] = new(null, null);
            return FrenchTransactionReporting15Validator.CheckRegistration(data,
                new FrenchReportingRegistrationEvidence(digest ?? Convert.ToHexString(SHA256.HashData(data)), groups));
        }
        static bool Error(FrenchReporting15Result result, string rule) => result.Issues.Any(i => i.Rule == rule && i.Severity == "error");
        var issuer = Assess(xml, invoice, aggregate);
        check(!issuer.Complete && Error(issuer, "FR-PPF-G1-69") && Error(issuer, "FR-PPF-G1-66"),
            "Explicit issuer binding checks the actual seller SIREN and preserves the separate buyer failure");
        var invoiceSeller = Assess(xml, invoice, aggregate with { AggregateSellerBinding = new("invoiceSeller", 0) });
        check(!invoiceSeller.Complete && Error(invoiceSeller, "FR-PPF-G1-69") && Error(invoiceSeller, "FR-PPF-G1-66"),
            "An authenticated aggregate-to-invoice seller link uses the selected invoice SIREN");
        var matching = Assess(xml, invoice, aggregate with { Seller = seller with { ReportedSirenKnownToInsee = true } });
        check(!matching.Complete && !Error(matching, "FR-PPF-G1-69") &&
            matching.Issues.Any(i => i.Rule == "FR-PPF-G1-69" && i.Severity == "information"),
            "Matching XML and registry evidence does not resolve the aggregate field conflict");
        var differentId = Assess(xml, invoice, aggregate with { AggregateSellerSiren = "987654321" });
        var differentLookup = Assess(xml, invoice, aggregate with { Seller = seller with { AssessedSiren = "987654321" } });
        var wrongGroup = Assess(xml, invoice, aggregate with { AggregateSellerBinding = new("invoiceSeller", 1) });
        var stale = Assess(xml, invoice, aggregate, new string('0', 64));
        check(!Error(differentId, "FR-PPF-G1-69") && !Error(differentLookup, "FR-PPF-G1-69") &&
            !Error(wrongGroup, "FR-PPF-G1-69") && !Error(stale, "FR-PPF-G1-69") &&
            Error(differentId, "FR-PPF-G1-66") && !differentId.Complete && !wrongGroup.Complete,
            "Mismatched identifiers, wrong group selectors and stale evidence cannot establish a seller failure");
        var buyerRole = Encoding.UTF8.GetBytes(report.Replace("<RoleCode>SE</RoleCode>", "<RoleCode>BY</RoleCode>"));
        var duplicateId = Encoding.UTF8.GetBytes(report.Replace("<Id schemeId=\"0002\">123456789</Id>",
            "<Id schemeId=\"0002\">123456789</Id><Id schemeId=\"0002\">987654321</Id>"));
        var attributedIssuer = Encoding.UTF8.GetBytes(report.Replace("<Id schemeId=\"0002\">", "<Id schemeId=\"0002\" agency=\"unknown\">"));
        var ambiguousRole = Assess(buyerRole, invoice, aggregate);
        var ambiguousId = Assess(duplicateId, invoice, aggregate);
        var ambiguousAttribute = Assess(attributedIssuer, invoice, aggregate);
        var independentAbsence = Assess(duplicateId, invoice, aggregate with
        { Seller = new(true, null), AggregateSellerSirenPresent = false });
        check(!Error(ambiguousRole, "FR-PPF-G1-69") && !Error(ambiguousId, "FR-PPF-G1-69") && !Error(ambiguousAttribute, "FR-PPF-G1-69") &&
            Error(ambiguousRole, "FR-PPF-G1-66") && Error(independentAbsence, "FR-PPF-G1-69") && !ambiguousId.Complete,
            "Buyer-role and duplicate issuer identifiers cannot be used as seller identity evidence");
        var conflictingAbsent = Assess(xml, invoice, aggregate with { AggregateSellerSirenPresent = false });
        var extraneous = Assess(xml, invoice, aggregate, extraIndex: 8);
        check(!Error(conflictingAbsent, "FR-PPF-G1-69") && Error(conflictingAbsent, "FR-PPF-G1-66") &&
            !extraneous.Complete && Error(extraneous, "FR-PPF-G1-69"),
            "Contradictory or unused binding evidence does not hide independent failures");
        var sellerMismatch = Assess(xml, invoice with { Seller = new(true, false) { AssessedSiren = "987654321" } }, aggregate);
        var attributedSeller = Encoding.UTF8.GetBytes(report.Replace("<CompanyId schemeId=\"0002\">123456789</CompanyId>",
            "<CompanyId schemeId=\"0002\" agency=\"unknown\">123456789</CompanyId>"));
        var unknownSellerAttribute = Assess(attributedSeller, invoice with { Seller = new(true, false) }, aggregate);
        var ambiguousBuyerXml = Encoding.UTF8.GetBytes(report.Replace("<CompanyId schemeId=\"0227\">USBuyer</CompanyId>",
            "<CompanyId schemeId=\"0227\" agency=\"unknown\">USBuyer</CompanyId>"));
        var ambiguousBuyer = Assess(ambiguousBuyerXml, invoice, aggregate);
        check(!ambiguousBuyer.Complete && !Error(ambiguousBuyer, "FR-PPF-G1-66") && Error(ambiguousBuyer, "FR-PPF-G1-69"),
            "Unrecognized buyer identifier attributes leave that comparison incomplete and preserve independent seller findings");
        var buyerMismatch = Assess(xml, invoice with { Buyer = new(true, false) { AssessedSiren = "987654321" } }, aggregate);
        var validBuyerXml = Encoding.UTF8.GetBytes(report.Replace("<CompanyId schemeId=\"0227\">USBuyer</CompanyId>",
            "<CompanyId schemeId=\"0002\">987654321</CompanyId>"));
        var wrongBuyerLookup = Assess(validBuyerXml, invoice with { Buyer = new(true, false) { AssessedSiren = "123456789" } }, aggregate);
        check(!Error(sellerMismatch, "FR-PPF-G1-65") && !Error(unknownSellerAttribute, "FR-PPF-G1-65") && Error(sellerMismatch, "FR-PPF-G1-69") &&
            Error(buyerMismatch, "FR-PPF-G1-66") && !Error(wrongBuyerLookup, "FR-PPF-G1-66") &&
            !wrongBuyerLookup.Complete && !sellerMismatch.Complete,
            "A registry lookup must match the invoice SIREN, while a missing buyer SIREN remains a separate violation");
    }
}
