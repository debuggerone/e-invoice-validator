using System.Security.Cryptography;
using EInvoice.Validation;

namespace SmokeCases.Documents;

internal static class IssuanceSafetyCases
{
    public static int Run(Action<bool, string> check)
    {
        var xml = "<invoice/>"u8.ToArray();
        var hash = SHA256.HashData(xml);
        var accepted = new Result([new Issue("xsd", "warning", "Synthetic warning")], true);
        check(ReferenceEquals(IssuanceSafety.CheckValidation(xml, hash, accepted), accepted), "Issuance retains a bounded valid validation result");
        check(!IssuanceSafety.CheckValidation(xml, hash, new Result(null!, true)).Complete, "Issuance refuses a malformed worker result");
        check(!IssuanceSafety.CheckValidation(xml, hash, new Result([new Issue("xsd", "error", new string('x', 16385))], true)).Complete,
            "Issuance refuses oversized diagnostics");
        xml[0] ^= 1;
        check(!IssuanceSafety.CheckValidation(xml, hash, accepted).Complete, "Issuance refuses bytes modified during validation");
        check(IssuanceSafety.IsIssuancePath("/V1/INVOICES/ISSUE-XML/") && IssuanceSafety.IsIssuancePath("/v1/invoices/issue-existing-pdf") &&
            !IssuanceSafety.IsIssuancePath("/v1/invoices/validate"), "Issuance policy matches route casing and trailing slashes");
        return 5;
    }
}
