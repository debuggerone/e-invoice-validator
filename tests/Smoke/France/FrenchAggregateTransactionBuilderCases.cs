using System.Xml.Linq;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchAggregateTransactionBuilderCases
{
    internal static void Run(Action<bool, string> check)
    {
        var envelope = new FrenchReporting15Envelope("REPORT-1", "IN", new DateTime(2026, 12, 9),
            "123456789", "0002", "Sender", "SE", "123456789", "Issuer", "SE",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 10));
        var transaction = new FrenchAggregateTransaction15(new DateOnly(2026, 12, 5), "EUR", "TLB1", 100m, 20m, [new(20m, 100m, 20m)])
        { TransactionCount = 2, TaxTotalCurrency = "EUR" };
        var result = FrenchAggregateTransaction15DocumentBuilder.Create(envelope, [transaction]);
        var group = XDocument.Parse(System.Text.Encoding.UTF8.GetString(result.Xml)).Root?.Element("TransactionsReport")?.Element("Transactions");
        check(!result.FullCoverageEstablished && !result.SelectedSchemaChecked && (string?)group?.Element("Date") == "20261205" &&
            (string?)group?.Element("CategoryCode") == "TLB1" && (string?)group?.Element("TransactionsCount") == "2" &&
            (string?)group?.Element("TaxSubtotal")?.Element("TaxTotal") == "20",
            "Aggregate builder writes selected flow 10.3 fields and retains explicit partial coverage");
        var descriptor = System.Text.Encoding.UTF8.GetBytes("""{"schemaVersion":1,"standard":"afnor-xp-z12-012","version":"1.5","sourceArchiveSha256":"0000000000000000000000000000000000000000000000000000000000000000","lists":{"currency":["EUR"]}}""");
        var lists = French15CodeLists.Load(descriptor, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(descriptor)));
        var listed = FrenchAggregateTransaction15DocumentBuilder.Create(envelope, [transaction], null, null, lists);
        var invalidCurrencyRejected = false;
        try { FrenchAggregateTransaction15DocumentBuilder.Create(envelope, [transaction with { Currency = "USD" }], null, null, lists); }
        catch (InvalidDataException) { invalidCurrencyRejected = true; }
        check(listed.CodeListDescriptorSha256 == lists.DescriptorSha256 && invalidCurrencyRejected,
            "Aggregate currency validation uses the selected trusted code list and records its identity");
        var service = transaction with { Category = "TPS1" };
        var withDueCode = service with { TaxDueDateTypeCode = "3" };
        var serviceReport = FrenchAggregateTransaction15DocumentBuilder.Create(envelope, [service]);
        var dueReport = FrenchAggregateTransaction15DocumentBuilder.Create(envelope, [withDueCode]);
        var evidence = new FrenchReportingVatOptionEvidence(dueReport.OutputSha256,
            new Dictionary<int, FrenchReportingVatOptionContext> { [0] = new(true, true) });
        var validated = FrenchAggregateTransaction15DocumentBuilder.Create(envelope, [withDueCode], null, null, null, evidence);
        check(validated.OutputSha256 == dueReport.OutputSha256 && !validated.FullCoverageEstablished &&
            Refuses(envelope, service, evidence with { InputSha256 = serviceReport.OutputSha256 }) &&
            Refuses(envelope, withDueCode, evidence with { InputSha256 = serviceReport.OutputSha256 }) &&
            Refuses(envelope, withDueCode, evidence with { ByGroup = new Dictionary<int, FrenchReportingVatOptionContext>() }),
            "Aggregate VAT-on-debits validation requires matching, sufficient evidence and the applicable due-date field");
        static bool Refuses(FrenchReporting15Envelope context, FrenchAggregateTransaction15 value,
            FrenchReportingVatOptionEvidence? vatOptionEvidence = null)
        {
            try { FrenchAggregateTransaction15DocumentBuilder.Create(context, [value], null, null, null, vatOptionEvidence); return false; }
            catch (InvalidDataException) { return true; }
        }
        check(Refuses(envelope, transaction with { TaxExclusiveAmount = 101m }) &&
            Refuses(envelope, transaction with { Date = new DateOnly(2026, 12, 11) }) &&
            Refuses(envelope, transaction with { TaxAmount = 20.001m }),
            "Aggregate builder rejects inconsistent totals, future dates and excessive amount precision");
    }
}
