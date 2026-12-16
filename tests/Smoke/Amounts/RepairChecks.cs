using EInvoice.Repair;
using EInvoice.Validation;
using System.Text;

namespace SmokeCases.Amounts;

internal static class RepairChecks
{
    internal static async Task Run()
    {
        const string source = """
            <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
              xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
              xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cbc:ID>X</cbc:ID><cbc:IssueDate>2026-01-02</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>
              <cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>
              <cac:LegalMonetaryTotal><cbc:LineExtensionAmount currencyID="EUR"> 10.00 </cbc:LineExtensionAmount>
              <cbc:PayableAmount currencyID="EUR">10.00</cbc:PayableAmount></cac:LegalMonetaryTotal>
            </Invoice>
            """;
        var original = Encoding.UTF8.GetBytes(source);
        var digest = new string('a', 64);
        var calls = 0;
        var engine = new InvoiceRepair("1", digest, (_, _) =>
        {
            calls++;
            return Task.FromResult(new Result([], true));
        });
        var preview = await engine.RunAsync(original, []);
        if (preview.Xml != null || preview.Plan.Changes.Single().Id != "format") throw new Exception("Unexpected repair plan.");
        var hash = preview.Plan.SourceSha256;
        var result = await engine.RunAsync(original, ["format"], hash, digest);
        if (calls != 3 || result.Xml == null || Encoding.UTF8.GetString(original) != source ||
            (await engine.RunAsync(result.Xml, [])).Plan.Changes.Count != 0)
            throw new Exception("Repair must revalidate a copy and be idempotent.");
        async Task Reject(byte[] xml, string id)
        {
            try { await engine.RunAsync(xml, [id], hash, digest); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid repair was applied.");
        }
        await Reject(original, "payment");
        await Reject(result.Xml, "format");
        var signed = Encoding.UTF8.GetBytes(source.Replace("</Invoice>", "<cac:Signature/></Invoice>"));
        try { await engine.RunAsync(signed, []); }
        catch (InvalidDataException) { return; }
        throw new Exception("Signed input was accepted.");
    }
}
