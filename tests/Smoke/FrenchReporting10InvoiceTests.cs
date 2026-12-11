using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

internal static class FrenchReporting10InvoiceTests
{
    internal static void Run()
    {
        static void Assert(bool condition) { if (!condition) throw new Exception("Flow 10.1 invoice assertion failed."); }
        static bool Has(FrenchReporting15Result result, string rule) => result.Issues.Any(x => x.Rule == rule);
        var seller = new FrenchReportingParty15("FRSeller", "Seller") { IdScheme = "0227", Country = "FR" };
        var buyer = new FrenchReportingParty15("DEBuyer", "Buyer") { IdScheme = "0227", Country = "DE" };
        var view = new FrenchReportingView15("INV-1", "380", "B1", seller, buyer, null, 0m, null, 100m, 100m, null, null,
            [], [new FrenchReportingTax15("Export", 100m, 0m) { CategoryCode = "E", Rate = 0m, ExemptionCode = "VATEX-EU-132" }])
        {
            IssueDate = new DateOnly(2026, 11, 1), InvoiceCurrency = "EUR",
            SellerTaxRepresentative = new FrenchReportingTaxRepresentative15("FR123", "VA"),
            DocumentAdjustments = [new(false, 10m, "S", 20m), new(true, 2m, "O", null)]
        };
        var invoice = FrenchReporting15InvoiceFragment.Create(view);
        var envelope = new FrenchReporting15Envelope("REPORT-1", "IN", new DateTime(2026, 12, 9),
            "123456789", "0002", "Sender", "SE", "123456789", "Issuer", "SE",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 10));
        var document = FrenchReporting15DocumentBuilder.Create(envelope, [view]);
        Assert(!document.FullCoverageEstablished && Encoding.UTF8.GetString(document.Xml).Contains("<SellerTaxRepresentative>"));
        Assert(!invoice.Elements("Line").Any());
        Assert((string?)invoice.Element("SellerTaxRepresentative")?.Element("TaxRegistrationId")?.Attribute("schemeId") == "VA");
        var adjustments = invoice.Elements("AllowanceCharge").ToArray();
        Assert(adjustments.Length == 2 && (string?)adjustments[0].Attribute("ChargeIndicator") == "false" &&
            (string?)adjustments[0].Element("TaxCategoryCode") == "S" && (string?)adjustments[0].Element("TaxPercent") == "20" &&
            (string?)adjustments[1].Attribute("ChargeIndicator") == "true" && (string?)adjustments[1].Element("TaxPercent") == "0");
        var rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { DocumentAdjustments = [new(false, 10m, "S", null)] }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);
        rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { HasUnallocatedSourceHeaderData = true }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);
        rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { SellerTaxRepresentative = null }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);
        rejected = false;
        try { FrenchReporting15InvoiceFragment.Create(view with { Buyer = buyer with { Country = null } }); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected);

        byte[] Report(string body) => Encoding.UTF8.GetBytes("<Report><TransactionsReport><Invoice>" + body + "</Invoice></TransactionsReport></Report>");
        var structure = FrenchTransactionReporting15Validator.CheckInvoiceStructure(Report(invoice.ToString()));
        Assert(!structure.Complete || structure.Issues.Count > 0); // A nested invoice is not a valid invoice body.
        var serialized = Encoding.UTF8.GetBytes("<Report><TransactionsReport>" + invoice + "</TransactionsReport></Report>");
        Assert(FrenchTransactionReporting15Validator.CheckInvoiceStructure(serialized) is { Complete: true, Issues.Count: 0 });
        var missingUnit = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(serialized).Replace("<TaxAmount CurrencyCode=\"EUR\">", "<TaxAmount>"));
        Assert(Has(FrenchTransactionReporting15Validator.CheckInvoiceStructure(missingUnit), "FR-REPORTING-10-1-CARDINALITY"));
        var missingCountry = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(serialized).Replace("<CountryId>DE</CountryId>", ""));
        Assert(Has(FrenchTransactionReporting15Validator.CheckInvoiceStructure(missingCountry), "FR-REPORTING-10-1-CARDINALITY"));
        var duplicatedBuyer = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(serialized).Replace("</Buyer>", "</Buyer><Buyer/>"));
        Assert(!FrenchTransactionReporting15Validator.CheckInvoiceStructure(duplicatedBuyer).Complete);
        var categoryE = "<TaxSubTotal><TaxCategory><Code>E</Code></TaxCategory></TaxSubTotal>";
        var badTax = Report(categoryE + "<AllowanceCharge ChargeIndicator=\"false\"><TaxCategoryCode>S</TaxCategoryCode></AllowanceCharge>" +
            "<AllowanceCharge ChargeIndicator=\"true\"><TaxCategoryCode>L</TaxCategoryCode></AllowanceCharge>");
        var taxResult = FrenchTransactionReporting15Validator.CheckTaxDetails(badTax);
        Assert(Has(taxResult, "FR-PPF-G1-102") && Has(taxResult, "FR-PPF-G6-18") && Has(taxResult, "FR-PPF-G2-31"));
        var goodTax = Report(categoryE + "<SellerTaxRepresentative><TaxRegistrationId schemeId=\"VA\">FR123</TaxRegistrationId></SellerTaxRepresentative>" +
            "<AllowanceCharge ChargeIndicator=\"0\"><TaxCategoryCode>O</TaxCategoryCode></AllowanceCharge>");
        Assert(FrenchTransactionReporting15Validator.CheckTaxDetails(goodTax) is { Complete: true, Issues.Count: 0 });
        var ambiguousTax = Report(categoryE + "<Seller><TaxRegistrationId>A</TaxRegistrationId><TaxRegistrationId>B</TaxRegistrationId></Seller>");
        Assert(!FrenchTransactionReporting15Validator.CheckTaxDetails(ambiguousTax).Complete);

        var registrationReport = Report("<Seller><CompanyId schemeId=\"0002\">123456789</CompanyId></Seller>" +
            "<Buyer><CompanyId schemeId=\"0227\">DEBuyer</CompanyId></Buyer>");
        var hash = Convert.ToHexString(SHA256.HashData(registrationReport));
        var evidence = new FrenchReportingRegistrationEvidence(hash, new Dictionary<int, FrenchReportingRegistrationContext>
        {
            [0] = new(new(true, true), new(false, null))
        });
        Assert(FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, evidence) is { Complete: true, Issues.Count: 0 });
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, null).Complete);
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, evidence with { InputSha256 = new string('0', 64) }).Complete);
        var buyerRegistered = evidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, true), new(true, null)) } };
        Assert(Has(FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, buyerRegistered), "FR-PPF-G1-66"));
        var altered = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(registrationReport).Replace("123456789", "987654321"));
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(altered, evidence).Complete);
        var unknownRegistry = evidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, null), new(false, null)) } };
        Assert(!FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, unknownRegistry).Complete);
        var unlisted = evidence with { ByGroup = new Dictionary<int, FrenchReportingRegistrationContext> { [0] = new(new(true, false), new(false, null)) } };
        Assert(Has(FrenchTransactionReporting15Validator.CheckRegistration(registrationReport, unlisted), "FR-PPF-G1-65"));
        var composite = FrenchTransactionReporting15Composite.Check(registrationReport, new DateOnly(2026, 12, 1), false, null,
            null, null, null, null, null, null, null, buyerRegistered);
        Assert(composite.Outcome == "rejected" && composite.Issues.Any(x => x.Rule == "FR-PPF-G1-66"));
    }
}
