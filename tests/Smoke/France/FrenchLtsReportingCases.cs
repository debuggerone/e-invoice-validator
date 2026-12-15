// Regression witnesses for French transmission contexts and invoice-to-report field conversions.
using EInvoice.SDK.France;
using Map = EInvoice.SDK.France.FrenchReporting15Mapping;

namespace SmokeCases.France;

internal static class FrenchLtsReportingCases
{
    internal static void Run(Action<bool, string> check)
    {
        CheckTransmissions(check);
        CheckReferences(check);
        CheckText(check);
        CheckTaxes(check);
        CheckPrices(check);
    }

    private static void CheckTransmissions(Action<bool, string> check)
    {
        foreach (var (stamp, valid) in new[] { ("20280229235959", true), ("20280229240000", false), ("20280229235960", false) })
        {
            var xml = System.Text.Encoding.UTF8.GetBytes($"<Report><ReportDocument><IssueDateTime><DateTimeString>{stamp}</DateTimeString></IssueDateTime></ReportDocument></Report>");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(xml));
            var evidence = FrenchReporting15Timestamp.Check(xml, new(hash, stamp, true));
            var timing = FrenchReporting15Supplement.CheckXmlTiming(xml, new DateOnly(2028, 2, 29));
            check(evidence.Complete == valid && timing.Issues.Any(i => i.Rule == "FR-PPF-G7-53" && i.Severity == "error") == !valid,
                $"Reporting timestamp and evidence agree on format 204 for {stamp}");
        }
        var general = new FrenchReporting15Fields("ORG_1", "CO", "MO", "0002", "123456789", "SE");
        var platform = new FrenchReporting15Fields("PAPPF_1", "RE", "IN", "0238", "0001", "WK");
        foreach (var valid in new[] { general, platform })
        {
            foreach (var operation in new[] { valid.OperationType, null })
            {
                var result = FrenchReporting15Supplement.Check(valid with { OperationType = operation });
                check(result.Complete && result.Issues.Count == 0,
                    $"Valid transmission {valid.TransmissionId} with operation {operation ?? "absent"}");
            }

            void Reject(FrenchReporting15Fields input, string rule, bool complete = true)
            {
                var result = FrenchReporting15Supplement.Check(input);
                check(result.Complete == complete && result.Issues.Count == 1 && result.Issues[0].Rule == rule,
                    $"{rule} rejects {valid.TransmissionId} mutation {input}");
            }

            Reject(valid with { TransmissionId = " " }, "BR-FR-EREP-00", false);
            Reject(valid with { TransmissionType = "ZZ" }, "BR-FR-EREP-01");
            Reject(valid with { OperationType = "RE" }, "BR-FR-EREP-02");
            Reject(valid with { SenderId = valid.SenderId![1..] }, "BR-FR-EREP-03");
            Reject(valid with { SenderId = "１" + valid.SenderId![1..] }, "BR-FR-EREP-03");
            Reject(valid with { SenderRole = "XX" }, "BR-FR-EREP-04");
        }

        var mixed = FrenchReporting15Supplement.Check(platform with
        {
            TransmissionType = general.TransmissionType, OperationType = general.OperationType,
            SenderId = general.SenderId, SenderRole = general.SenderRole
        });
        check(mixed.Complete && mixed.Issues.Count == 4 && mixed.Issues.Select(i => i.Rule).ToHashSet()
            .SetEquals(["BR-FR-EREP-01", "BR-FR-EREP-02", "BR-FR-EREP-03", "BR-FR-EREP-04"]),
            "Public transmissions retain all independent violations of the general-to-platform boundary");
    }

    private static void CheckReferences(Action<bool, string> check)
    {
        // The historical BR-FR-MAP-01 shortening rule is retired. Never silently shorten the ID.
        var id = new string('A', 34) + "📄";
        check(Map.MapInvoiceId(id) == id && Rejects(() => Map.MapInvoiceId(id + "X")),
            "Reporting keeps 35 Unicode characters and rejects an overlong invoice ID");
        var leap = new DateOnly(2024, 2, 29);
        check(FrenchGlobalRebate15Mapping.Map("262", "C-8", leap) == new FrenchGlobalRebate15Fields("381", "C-8", leap),
            "BR-FR-MAP-02 derives the previous credit reference from the contract and period");
        check(Rejects(() => FrenchGlobalRebate15Mapping.Map("262", " ", leap)) &&
            Rejects(() => FrenchGlobalRebate15Mapping.Map("262", "C-8", null)) &&
            Rejects(() => FrenchGlobalRebate15Mapping.Map("381", "C-8", leap)),
            "BR-FR-MAP-02 rejects missing contract facts and ordinary credit notes");
        foreach (var (source, expected) in new[] { ("389","380"), ("261","381"), ("501","393"),
            ("502","396"), ("500","386"), ("471","384"), ("473","472") })
            check(Map.MapBidirectionalInverseType(source) == expected, $"BR-FR-BDMAP-01 inverse document type {source}");
        check(Rejects(() => Map.MapBidirectionalInverseType("380")), "BR-FR-BDMAP-01 rejects an ordinary purchase as self-billed");
        foreach (var (country, post, expected) in new[] { ("FR","97300","GF"), ("FR","97600","YT"),
            ("FR","97500","FR"), ("BE","97600","BE"), ("GP","97100","FR"), ("MQ","97200","FR"), ("RE","97400","FR") })
            check(Map.MapCountry(country, post) == expected, $"BR-FR-MAP-14 maps {country} {post}");
        check(Map.MapUblDate("2024-02-29") == "20240229", "BR-FR-MAP-23 retains a valid leap day");
        foreach (var invalid in new[] { "2025-02-29", "2024-2-29", "20240229", "2024-02-29Z" })
            check(Rejects(() => Map.MapUblDate(invalid)), $"BR-FR-MAP-23 rejects {invalid}");
    }

    private static void CheckText(Action<bool, string> check)
    {
        const string marker = "MEMBRE_ASSUJETTI_UNIQUE";
        FrenchReportingNote[] notes = [new("TXT", marker), new("AAB", marker), new("BLU", "x"), new("TXD", marker), new("TXD", "other")];
        var required = Map.MapNotes(notes);
        check(required.Select(n => n.SubjectCode).SequenceEqual(["AAB", "BLU", "TXD", "TXD"]),
            "BR-FR-MAP-04 retains required subjects and repeated occurrences in source order");
        check(required.Count == 4 && required[0].Content == marker && required[2].Content == "Membre d'un assujetti unique" &&
            required[3].Content == "other" && Map.MapNotes(notes, true)[0] == notes[0],
            "BR-FR-MAP-06 and BR-FR-MAP-07 translate only the exact TXD marker");
        foreach (var (rule, limit) in new[] { ("BR-FR-MAP-17", 255), ("BR-FR-MAP-18", 1024),
            ("BR-FR-MAP-19", 10), ("BR-FR-MAP-20", 100) })
        {
            var boundary = new string('a', limit - 1) + "📄";
            check(Map.TruncateReportingText(boundary, limit) == boundary &&
                Map.TruncateReportingText(boundary + "b", limit) == boundary, $"{rule} preserves Unicode at {limit} characters");
        }
    }

    private static void CheckTaxes(Action<bool, string> check)
    {
        check(Map.SelectReportingVatAmount("EUR", 12m, null, null) == 12m &&
            Map.SelectReportingVatAmount("USD", 12m, "EUR", 0m) == 0m &&
            Rejects(() => Map.SelectReportingVatAmount("USD", 12m, "GBP", 10m)) &&
            Rejects(() => Map.SelectReportingVatAmount("USD", 12m, "EUR", null)),
            "BR-FR-MAP-05 distinguishes zero accounting VAT from missing or non-EUR VAT");
        const string franchise = "VATEX-FR-FRANCHISE";
        check(Map.MapVatExemption("E", franchise, "reason") == new FrenchReportingVatExemption("Z", null, null) &&
            Map.MapVatExemption("O", franchise, "reason") == new FrenchReportingVatExemption("O", franchise, "reason"),
            "BR-FR-MAP-08 and BR-FR-MAP-09 only convert the exempt franchise combination");
        foreach (var rate in new[] { 0m, 10m, 13m, 20m, 8.5m, 19.6m, 2.1m, 5.5m, 7m, 20.6m, 1.05m, 0.9m, 1.75m, 9.2m, 9.6m })
            check(Map.MapReportingVatRate("S", rate) == rate, $"BR-FR-MAP-12 preserves the reporting rate {rate}");
        check(Rejects(() => Map.MapReportingVatRate("S", 20.001m)) && Rejects(() => Map.MapReportingVatRate("S", -1m)),
            "BR-FR-MAP-12 does not round unsupported rates to a listed value");
        var descriptions = new Dictionary<string, string> { ["EX"] = "Known exemption" };
        check(Map.MapVatExemption("E", "EX", null, descriptions).Reason == "Known exemption" &&
            Rejects(() => Map.MapVatExemption("E", "UNKNOWN", null, descriptions)),
            "BR-FR-MAP-25 and BR-FR-MAP-26 require a verified description for a code alone");
        check(Map.MapVatExemption("E", null, "reason") == new FrenchReportingVatExemption("E", "NR", "reason") &&
            Map.MapVatExemption("E", "EX", "source", descriptions).Reason == "source",
            "BR-FR-MAP-27 and BR-FR-MAP-28 supply a missing code without overwriting the source");
        check(Map.MapVatDueDateCode("29", "CII") == "5" && Map.MapVatDueDateCode("35", "UBL") == "3" &&
            Map.MapVatDueDateCode("29", "UBL") == "29" && Rejects(() => Map.MapVatDueDateCode("35", null)),
            "BR-FR-MAP-29 binds tax point conversion to the source syntax");
        check(Map.MapReportingVatRate("O", null) == 0m && Rejects(() => Map.MapReportingVatRate("S", null)),
            "BR-FR-MAP-31 supplies a missing rate only for out-of-scope VAT");
    }

    private static void CheckPrices(Action<bool, string> check)
    {
        check(Map.MapItemPriceAdjustment([decimal.MaxValue, 0.01m], [decimal.MaxValue]) == 0.01m &&
            Map.MapItemPriceAdjustment([1m, 2m], [2m, 3m]) == -2m,
            "BR-FR-MAP-30 preserves exact cancellation and negative adjustment balances");
    }

    private static bool Rejects(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return true; }
        return false;
    }
}
