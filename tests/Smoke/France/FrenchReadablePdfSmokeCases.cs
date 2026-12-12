// Exercises the French readable PDF evidence and validation requirements.

using System.Text;

internal static class FrenchReadablePdfSmokeCases
{
    internal static void Run(Action<bool, string> check)
    {
        var readablePdfBytes = Encoding.ASCII.GetBytes("example-readable-pdf");
        var readableHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(readablePdfBytes));
        var readableEvidence = new EInvoice.SDK.France.FrenchReadablePdfEvidence(readableHash, true, null, null, null);
        var readableBefore = EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2027, 8, 31), readableEvidence);
        var readableMissing = EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2027, 9, 1), readableEvidence);
        var readableA = readableEvidence with { PdfA3A = new EInvoice.SDK.Hybrid.PdfAValidationResult(true, true, []) };
        var readableAccessible = readableA with { PdfUa = new EInvoice.SDK.France.FrenchPdfUaEvidence(true, true) };
        var readableNotAttached = EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2028, 7, 1), readableAccessible with { AttachedToInvoice = false });
        check(readableBefore.Complete && !readableMissing.Complete &&
              EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2027, 9, 1), readableA).Complete &&
              !EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2028, 7, 1), readableA).Complete &&
              readableNotAttached.Issues.Any(i => i.Rule == "AFNOR-READABLE-ATTACHMENT") &&
              !EInvoice.SDK.France.FrenchReadablePdfCompliance.Check(readablePdfBytes, new DateOnly(2026, 12, 1), readableEvidence with { PdfSha256 = new string('0', 64) }).Complete,
              "French readable PDF checks bind evidence and apply the dated accessibility requirements");
        check(FrenchReadablePdfCases.RunsValidatorsOnCapturedBytes() && FrenchReadablePdfCases.ValidatorFailureIsIncomplete(),
              "French readable PDF validators use captured bytes and preserve incomplete failures");
        check(FrenchReadablePdfCases.HybridReadFailureDoesNotBecomeAValidInvoice(),
              "French hybrid validation does not accept a failed PDF extraction");
    }
}
