// SPDX-License-Identifier: MIT
using System.Text;
using EInvoice.Diagnostics;

const string xml = """
<schematron-output xmlns="http://purl.oclc.org/dsdl/svrl">
  <failed-assert id="PEPPOL-EN16931-R010" flag="fatal" location="/Invoice"><text>Missing</text></failed-assert>
  <successful-report id="custom" role="info"><text>Keep me</text></successful-report>
</schematron-output>
""";
using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
var advice = Diagnostics.ReadSvrl(stream, Language.German);
if (advice.Count != 2 || advice[0].BusinessTerm != "BT-49" || !advice[0].Explanation.Contains("Käufers") ||
    advice[0].Source.Location != "/Invoice" || advice[0].Source.Severity != "fatal" ||
    advice[1].SuggestedFix != null || advice[1].Explanation != "Keep me" || !stream.CanRead)
    throw new Exception("SVRL mapping failed.");
foreach (var rule in new[] { "BR-06", "BR-CO-10", "BR-CO-15", "PEPPOL-EN16931-R008",
    "PEPPOL-EN16931-R010", "PEPPOL-EN16931-R020", "PEPPOL-EN16931-R120" })
{
    var finding = new Finding(rule, "source");
    var en = Diagnostics.Explain(finding);
    var de = Diagnostics.Explain(finding, Language.German);
    if (en.SuggestedFix == null || de.SuggestedFix == null || en.Explanation == de.Explanation)
        throw new Exception(rule);
}
