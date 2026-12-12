// Exercises French reporting mappings, notes, and intake limits.

using System.Text;

internal static class FrenchReportingMappingSmokeCases
{
    internal static void Run(Action<bool, string> check, string ciiHeaderSeller)
    {
        var mappedNotes = EInvoice.SDK.France.FrenchReporting15Mapping.MapNotes([new("AAB", "one"), new("TXD", "two"), new("OTHER", "three")]);
        var noteMeanings = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("ACC", EInvoice.SDK.France.FrenchNoteMeaning.FactoringSubrogation), new("SUR", EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation)]);
        var unknownMeaning = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("AAI", EInvoice.SDK.France.FrenchNoteMeaning.Unknown)]);
        var partialMeaning = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("SUR", EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation), new("AAI", EInvoice.SDK.France.FrenchNoteMeaning.Unknown)]);
        var otherMeaning = EInvoice.SDK.France.FrenchNoteMeaning15.Check([new("TXD", EInvoice.SDK.France.FrenchNoteMeaning.Other)]);
        var manyNoteFindings = EInvoice.SDK.France.FrenchNoteMeaning15.Check(Enumerable.Repeat(
            new EInvoice.SDK.France.FrenchClassifiedNote15("SUR", EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation), 1001));
        check(!manyNoteFindings.Complete && manyNoteFindings.Issues.Count == 1000 && manyNoteFindings.Issues.All(i => i.Rule == "BR-FR-07"),
            "French classified-note violations remain visible when the diagnostic limit is reached");
        check(noteMeanings.Complete && noteMeanings.Issues.Count == 1 && noteMeanings.Issues[0].Rule == "BR-FR-07" && !unknownMeaning.Complete,
              "French note subjects use caller-supplied meaning and leave unknown meaning incomplete");
        check(otherMeaning.Complete && otherMeaning.Issues.Count == 0, "French notes outside BR-FR-07 can be classified explicitly");
        check(!partialMeaning.Complete && partialMeaning.Issues.Any(i => i.Rule == "BR-FR-07" && i.Severity == "error"),
              "French classified-note violations remain visible alongside unknown meanings");
        const string classifiedUblNote = """<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:Note>#ABL#legal text</cbc:Note></Invoice>""";
        var boundNote = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedUblNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [0] = EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation });
        var unboundNote = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedUblNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning>());
        check(boundNote.Complete && boundNote.Issues.Count == 0 && !unboundNote.Complete,
              "French note classifications bind to ordered UBL invoice notes");
        var classifiedCiiNote = ciiHeaderSeller.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IncludedNote><a:Content>Factoring</a:Content><a:SubjectCode>ACC</a:SubjectCode></a:IncludedNote><a:TypeCode>380</a:TypeCode>");
        var requiredCiiNotes = ciiHeaderSeller.Replace("<a:TypeCode>380</a:TypeCode>", "<a:IncludedNote><a:Content>reviewed</a:Content><a:SubjectCode>PMT</a:SubjectCode></a:IncludedNote><a:IncludedNote><a:Content>reviewed</a:Content><a:SubjectCode>PMD</a:SubjectCode></a:IncludedNote><a:IncludedNote><a:Content>reviewed</a:Content><a:SubjectCode>AAB</a:SubjectCode></a:IncludedNote><a:TypeCode>380</a:TypeCode>");
        var requiredCiiReview = EInvoice.SDK.France.FrenchInvoice15NotesSupplement.CheckRequiredContent(Encoding.UTF8.GetBytes(requiredCiiNotes), new Dictionary<string, bool> { ["PMT"] = true, ["PMD"] = true, ["AAB"] = false });
        check(requiredCiiReview.Complete && requiredCiiReview.Issues.Any(i => i.Rule == "BR-FR-05"), "French required CII note content uses reviewed evidence");
        var ciiNoteGood = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedCiiNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [0] = EInvoice.SDK.France.FrenchNoteMeaning.FactoringSubrogation });
        var ciiNoteWrong = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedCiiNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [0] = EInvoice.SDK.France.FrenchNoteMeaning.LegalInformation });
        var ciiNoteOutOfRange = EInvoice.SDK.France.FrenchNoteMeaning15.CheckInvoiceXml(Encoding.UTF8.GetBytes(classifiedCiiNote), new Dictionary<int, EInvoice.SDK.France.FrenchNoteMeaning> { [1] = EInvoice.SDK.France.FrenchNoteMeaning.FactoringSubrogation });
        check(ciiNoteGood.Complete && ciiNoteGood.Issues.Count == 0 && ciiNoteWrong.Issues.Any(i => i.Rule == "BR-FR-07") && !ciiNoteOutOfRange.Complete,
              "French CII note classifications reject mismatches and invalid positions");
        var entityNotes = EInvoice.SDK.France.FrenchReporting15Mapping.MapNotes([new("TXD", "MEMBRE_ASSUJETTI_UNIQUE"), new("AAB", "MEMBRE_ASSUJETTI_UNIQUE")]);
        check(entityNotes.Count == 2 && entityNotes[0].Content == "Membre d'un assujetti unique" && entityNotes[1].Content == "MEMBRE_ASSUJETTI_UNIQUE", "French reporting translates only the TXD single-taxable-entity marker");
        var longReportingNote = new string('a', 1023) + "\U0001F4C4" + "trailing";
        var truncatedReportingNote = EInvoice.SDK.France.FrenchReporting15Mapping.MapNotes([new("AAB", longReportingNote)])[0].Content;
        check(truncatedReportingNote == new string('a', 1023) + "\U0001F4C4" && EInvoice.SDK.France.FrenchReporting15Mapping.TruncateReportingText("short") == "short", "French reporting text is limited without splitting a supplementary character");
        var frenchInvoiceLimits = EInvoice.SDK.France.FrenchInvoiceIntakePolicy.DefaultInvoiceXmlLimits;
        var frenchReadLimits = EInvoice.SDK.France.FrenchInvoiceIntakePolicy.DefaultInvoiceReadLimits;
        check(frenchInvoiceLimits.MaxBytes == 100_000_000 && frenchInvoiceLimits.MaxCharacters == 100_000_000 && frenchInvoiceLimits.MaxNodes == 4_000_000 &&
              frenchReadLimits.MaxBytes == 100_000_000 && frenchReadLimits.MaxSupportingDocumentTotalBytes == 100_000_000 && frenchReadLimits.MaxNodes == 4_000_000 &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(99_999_999, 0, frenchInvoiceLimits.MaxBytes) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.WithinCapacity &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(80_000_000, 20_000_001, frenchInvoiceLimits.MaxBytes) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.AboveFrenchThreshold,
              "French invoice XML defaults cover the below-threshold byte and character envelope and intake counts attachments");
        check(EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(30_000_000, 10_000_000, 40_000_000) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.WithinCapacity &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(30_000_000, 20_000_000, 40_000_000) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.InsufficientCapacity &&
              EInvoice.SDK.France.FrenchInvoiceIntakePolicy.Assess(80_000_000, 20_000_001, 120_000_000) == EInvoice.SDK.France.FrenchInvoiceIntakeOutcome.AboveFrenchThreshold,
              "French invoice intake distinguishes configured capacity from the total-size threshold including attachments");
        check(EInvoice.SDK.France.FrenchReporting15Mapping.TruncateReportingText("a\U0001F4C4b", 2) == "a\U0001F4C4" && EInvoice.SDK.France.FrenchReporting15Mapping.TruncateReportingText("abc", 0) == "", "French reporting field limits count Unicode characters");
        check(EInvoice.SDK.France.FrenchReporting15Mapping.MapInvoiceId("987654321-123456782-F202500125") == "987654321-123456782-F202500125" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapInvoiceId("xx\U0001F4C4" + new string('a', 18)) == "xx\U0001F4C4" + new string('a', 18) &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapCountry("FR", "97300") == "GF" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapCountry("GP", "97100") == "FR" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapVatDueDateCode("29", "CII") == "5" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapVatDueDateCode("35", "UBL") == "3", "French reporting preserves identifiers and maps territories and tax due-date codes");
        var reportingFranchise = EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", "VATEX-FR-FRANCHISE", "franchise");
        check(EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", "123456789") &&
            !EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0002", "12345678X") &&
            EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("0228", "1234567890") &&
            !EInvoice.SDK.France.FrenchReporting15Mapping.IsValidReportingPartyIdentifier("9999", "123456789"), "French reporting validates party identifier schemes and lengths");
        var reportingReason = EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", null, "exempt");
        var reportingCode = EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", "VATEX-TEST", null, new Dictionary<string, string> { ["VATEX-TEST"] = "verified description" });
        var missingVatexDescription = false;
        try { EInvoice.SDK.France.FrenchReporting15Mapping.MapVatExemption("E", "VATEX-TEST", null); }
        catch (InvalidDataException) { missingVatexDescription = true; }
        check(reportingFranchise.Category == "Z" && reportingFranchise.Code is null && reportingFranchise.Reason is null && reportingReason.Code == "NR" && reportingCode.Reason == "verified description" && missingVatexDescription, "French reporting maps franchise exemptions and requires verified VATEX descriptions");
        var rejectedReportingRate = false;
        try { EInvoice.SDK.France.FrenchReporting15Mapping.MapReportingVatRate("S", 19m); }
        catch (InvalidDataException) { rejectedReportingRate = true; }
        check(EInvoice.SDK.France.FrenchReporting15Mapping.MapReportingVatRate("O", null) == 0m &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapReportingVatRate("S", 19.6m) == 19.6m && rejectedReportingRate,
              "French reporting mapping uses permitted VAT rates and rejects unsupported rates");
        check(mappedNotes.Count == 2 && mappedNotes[0].Content == "one" && mappedNotes[1].Content == "two" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapVatRate("O", null) == 0m &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapUblDate("2026-12-10") == "20261210" &&
              EInvoice.SDK.France.FrenchReporting15Mapping.MapItemPriceAdjustment([3m, 2m], [7m]) == -2m,
              "French reporting mapping preserves individual notes, zero rate, date and negative adjustment");
    }
}
