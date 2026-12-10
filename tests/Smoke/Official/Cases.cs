// Checks official schemas and XRechnung profile selection with fixtures.

using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class Cases
{
    internal static void Run(string extracted)
    {
        var kosit = Path.Combine(extracted, "xrechnung-3.0.2-validator-configuration-2026-08-31");
        // Inventory comes only from the fresh, checksum-verified CI extraction.
        // This is an integration probe, not a production trust manifest.
        var assets = Directory.EnumerateFiles(kosit, "*", SearchOption.AllDirectories)
         .Select(p => new RuleAsset(Path.GetRelativePath(kosit, p).Replace(Path.DirectorySeparatorChar, '/'), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))))).ToArray();
        var manifest = new RuleAssetManifest("2026-08-31", "https://github.com/itplr-kosit/validator-configuration-xrechnung", "See upstream notices", assets);
        var entries = new[]{
   ("resources/ubl/2.1/xsd/maindoc/UBL-Invoice-2.1.xsd","Invoice","urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"),
   ("resources/ubl/2.1/xsd/maindoc/UBL-CreditNote-2.1.xsd","CreditNote","urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2"),
   ("resources/cii/16b/xsd/CrossIndustryInvoice_100pD16B.xsd","CrossIndustryInvoice","urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100")
  };
        var engine = new SaxonSchematron();
        var validator = new Validator(engine);
        foreach (var (entry, name, ns) in entries)
        {
            var schemas = VerifiedSchemaLoader.Load(kosit, manifest, entry, name == "CrossIndustryInvoice" ? null :
             ["resources/ubl/2.1/xsd/common/UBL-xmldsig-core-schema-2.1.xsd"], name == "CrossIndustryInvoice" ? null :
             ["resources/ubl/2.1/xsd/common/UBL-xmldsig-core-schema-2.1.xsd"]);
            if (!schemas.IsCompiled || !schemas.GlobalElements.Contains(new XmlQualifiedName(name, ns)))
                throw new Exception("Official schema root missing: " + name);
            var bytes = System.Text.Encoding.UTF8.GetBytes($"<{name} xmlns='{ns}'/>");
            var sheet = Path.Combine(kosit, name == "CrossIndustryInvoice" ? "resources/cii/16b/xsl/EN16931-CII-validation.xsl" : "resources/ubl/2.1/xsl/EN16931-UBL-validation.xsl");
            var result = validator.Validate(bytes, schemas, [sheet]);
            if (result.IsValid || !result.Issues.Any(x => x.Stage == "xsd" && x.Severity == "error"))
                throw new Exception("Official schema accepted empty " + name);
            Console.WriteLine("Official schema compiled and rejected empty " + name);
        }
        UblWriterSchemaCases.Run(kosit, manifest);
        // Load the scenario-derived manifest through the production registry.
        var registry = PortableRulePackage.Load(kosit);
        const string xrId = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0";
        const string process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
        foreach (var (name, ns) in new[] { ("Invoice", entries[0].Item3), ("CreditNote", entries[1].Item3), ("CrossIndustryInvoice", entries[2].Item3) })
        {
            var xml = name == "CrossIndustryInvoice" ?
             $"<r:CrossIndustryInvoice xmlns:r='{ns}' xmlns:a='urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'><r:ExchangedDocumentContext><a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>{process}</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter><a:GuidelineSpecifiedDocumentContextParameter><a:ID>{xrId}</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext></r:CrossIndustryInvoice>" :
             $"<{name} xmlns='{ns}' xmlns:cbc='urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'><cbc:CustomizationID>{xrId}</cbc:CustomizationID><cbc:ProfileID>{process}</cbc:ProfileID></{name}>";
            var result = registry.Validate(System.Text.Encoding.UTF8.GetBytes(xml), "2026-08-31", validator);
            if (result.IsValid || !result.Issues.Any(i => i.Stage == "xsd" && i.Severity == "error") || result.Issues.Any(i => i.Stage == "profile"))
                throw new Exception("XRechnung registry failed to select expected schema: " + name);
            var wrong = registry.Validate(System.Text.Encoding.UTF8.GetBytes(xml.Replace(process, "urn:unknown")), "2026-08-31", validator);
            // The pinned KoSIT scenario selector uses the syntax and specification ID;
            // process requirements are evaluated by its XSD/Schematron steps.
            if (wrong.IsValid || !wrong.Issues.Any(i => i.Stage == "xsd" && i.Severity == "error") || wrong.Issues.Any(i => i.Stage == "profile"))
                throw new Exception("XRechnung scenario did not select schema for another process: " + name);
            var missingProcess = name == "CrossIndustryInvoice"
              ? xml.Replace($"<a:BusinessProcessSpecifiedDocumentContextParameter><a:ID>{process}</a:ID></a:BusinessProcessSpecifiedDocumentContextParameter>", "")
              : xml.Replace($"<cbc:ProfileID>{process}</cbc:ProfileID>", "");
            var missing = registry.Validate(System.Text.Encoding.UTF8.GetBytes(missingProcess), "2026-08-31", validator);
            if (missing.IsValid || !missing.Issues.Any(i => i.Stage == "xsd" && i.Severity == "error") || missing.Issues.Any(i => i.Stage == "profile"))
                throw new Exception("XRechnung scenario did not select schema without a process: " + name);
            // Conflicting profile declarations must not fall back to another registered profile.
            foreach (var (label, conflict) in new[]{
    ("unknown specification",xml.Replace(xrId,"urn:unknown:specification")),
    ("conflicting specification",name=="CrossIndustryInvoice"
      ?xml.Replace("</a:GuidelineSpecifiedDocumentContextParameter>","</a:GuidelineSpecifiedDocumentContextParameter><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn:conflicting</a:ID></a:GuidelineSpecifiedDocumentContextParameter>")
      :xml.Replace("</cbc:CustomizationID>","</cbc:CustomizationID><cbc:CustomizationID>urn:conflicting</cbc:CustomizationID>"))
   })
            {
                var rejected = registry.Validate(System.Text.Encoding.UTF8.GetBytes(conflict), "2026-08-31", validator);
                if (rejected.IsValid || !rejected.Issues.Any(i => i.Stage == "profile") || rejected.Issues.Any(i => i.Stage == "schematron"))
                    throw new Exception("Profile conflict accepted: " + name + " / " + label);
                Console.WriteLine("PASS profile conflict: " + name + " / " + label);
            }
            Console.WriteLine("XRechnung registry selected " + name + " independently of process");
        }
        // Exercise both official CIUS stylesheets independently of the generic EN16931 rules.
        foreach (var (syntax, rootName, ns) in new[]{
   ("UBL","Invoice",entries[0].Item3),
   ("UBL","CreditNote",entries[1].Item3),
   ("CII","CrossIndustryInvoice",entries[2].Item3)
  })
        {
            var sheet = Path.Combine(kosit, "resources/xrechnung/3.0.2/xsl/XRechnung-" + syntax + "-validation.xsl");
            var report = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes($"<{rootName} xmlns='{ns}'/>"), sheet);
            XNamespace xrSvrl = "http://purl.oclc.org/dsdl/svrl";
            if (report.Root?.Name != xrSvrl + "schematron-output" || !report.Descendants(xrSvrl + "failed-assert").Any())
                throw new Exception("XRechnung CIUS did not report missing mandatory data: " + rootName);
            Console.WriteLine("Official XRechnung CIUS executed for " + rootName);
        }
        XNamespace svrl = "http://purl.oclc.org/dsdl/svrl";
        foreach (var (folder, sheet, name, ns) in new[]{
    ("en16931-ubl-1.3.17","xslt/EN16931-UBL-validation.xslt","Invoice",entries[0].Item3),
    ("en16931-cii-1.3.17","xslt/EN16931-CII-validation.xslt","CrossIndustryInvoice",entries[2].Item3)
  })
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes($"<{name} xmlns='{ns}'/>");
            var report = engine.Evaluate(bytes, Path.Combine(extracted, folder, sheet));
            if (report.Root?.Name != svrl + "schematron-output" || !report.Descendants(svrl + "failed-assert").Any())
                throw new Exception("Official Schematron did not reject empty " + name);
            Console.WriteLine("Official Schematron emitted failed assertions for " + name);
        }
        // The fixture files are downloaded from a pinned upstream release and verified before execution.
        var fixtureRoot = Path.GetFullPath("var/ci/cen-fixtures");
        var fixtureLock = System.Text.Json.JsonDocument.Parse(File.ReadAllText("tests/Conformance/cen-fixtures.lock.json"));
        foreach (var fixture in fixtureLock.RootElement.GetProperty("fixtures").EnumerateArray())
        {
            var name = Path.GetFileName(fixture.GetProperty("path").GetString())!;
            var syntax = fixture.GetProperty("syntax").GetString();
            var expected = fixture.GetProperty("expected").GetString();
            var bytes = File.ReadAllBytes(Path.Combine(fixtureRoot, name));
            var sheet = syntax == "cii" ? "en16931-cii-1.3.17/xslt/EN16931-CII-validation.xslt" : "en16931-ubl-1.3.17/xslt/EN16931-UBL-validation.xslt";
            var report = engine.Evaluate(bytes, Path.Combine(extracted, sheet));
            if (report.Root?.Name != svrl + "schematron-output")
                throw new Exception("Invalid official SVRL: " + name);
            var failed = report.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
            if ((failed.Length == 0) != (expected == "valid"))
                throw new Exception("Official fixture expectation mismatch: " + name + "; rules: " + string.Join(",", failed.Select(x => (string?)x.Attribute("id"))));
            Console.WriteLine("Official fixture " + name + ": " + expected);
            // Record only explicitly asserted, successful negative tests, not incidental diagnostics.
            void Evidence(string rule, string test)
            {
                var evidencePath = Environment.GetEnvironmentVariable("RULE_COVERAGE_EVIDENCE");
                if (string.IsNullOrWhiteSpace(evidencePath))
                    return;
                var source = Path.Combine(extracted, sheet);
                var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))).ToLowerInvariant();
                // This path executes the stylesheet directly; it does not establish that
                // the witness passes XSD or the complete native validation pipeline.
                var row = System.Text.Json.JsonSerializer.Serialize(new
                {
                    standard = "EN16931",
                    version = "1.3.17",
                    profile = syntax,
                    syntax,
                    fixture = name,
                    source = $"xslt/{Path.GetFileName(source)}",
                    sha256 = sha,
                    rule_id = rule,
                    test,
                    outcome = "schematron-negative-confirmed"
                });
                File.AppendAllText(evidencePath, row + Environment.NewLine);
            }

            // Opt-in discovery: derive all assertion IDs from the actual official stylesheet.
            // Discovery is not a targeted passing test; keep candidates separate from RULE_COVERAGE_EVIDENCE.
            var discoveryPath = Environment.GetEnvironmentVariable("RULE_DISCOVERY_ALL") ?? Environment.GetEnvironmentVariable("RULE_DISCOVERY_BATCH_001");
            if (expected == "valid" && !string.IsNullOrWhiteSpace(discoveryPath))
            {
                var stylesheet = XDocument.Load(Path.Combine(extracted, sheet));
                XNamespace xsl = "http://www.w3.org/1999/XSL/Transform";
                var targets = stylesheet.Descendants(svrl + "failed-assert").Select(a => (string?)a.Attribute("id") ?? a.Elements(xsl + "attribute").FirstOrDefault(x => (string?)x.Attribute("name") == "id" && !x.HasElements && x.Attribute("select") == null)?.Value.Trim()).ToArray();
                if (targets.Length == 0 || targets.Any(x => string.IsNullOrWhiteSpace(x) || x.Contains("{") || x.Contains("}")))
                    throw new Exception("Unresolved official assertion IDs: " + sheet);
                var ruleIds = targets.Select(x => x!).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                var pending = new HashSet<string>(ruleIds, StringComparer.Ordinal);
                var sourcePath = Path.Combine(extracted, sheet);
                var sourceHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sourcePath))).ToLowerInvariant();
                var fixtureHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                using var discoveryInput = new MemoryStream(bytes, false);
                using var discoveryReader = XmlReader.Create(discoveryInput, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var original = XDocument.Load(discoveryReader);
                var elements = original.Root!.Descendants().ToArray();
                for (int index = 0; index < elements.Length && pending.Count > 0; index++)
                {
                    var element = elements[index];
                    var operations = new List<string> { "remove", "duplicate" };
                    if (!element.HasElements)
                        operations.AddRange(new[] { "empty", "invalid-code", "zero", "negative", "fraction" });
                    for (int a = 0; a < element.Attributes().Count(x => !x.IsNamespaceDeclaration); a++)
                    {
                        operations.Add("remove-attribute:" + a);
                        operations.Add("invalid-attribute:" + a);
                    }
                    foreach (var operation in operations)
                    {
                        if (pending.Count == 0)
                            break;
                        var doc = new XDocument(original);
                        var node = doc.Root!.Descendants().ElementAt(index);
                        switch (operation)
                        {
                            case "remove":
                                node.Remove();
                                break;
                            case "duplicate":
                                node.AddAfterSelf(new XElement(node));
                                break;
                            case "empty":
                                node.Value = "";
                                break;
                            case "invalid-code":
                                node.Value = "ZZZ";
                                break;
                            case "zero":
                                node.Value = "0";
                                break;
                            case "negative":
                                node.Value = "-1";
                                break;
                            case "fraction":
                                node.Value = "1.001";
                                break;
                            default:
                                var parts = operation.Split(':');
                                var attribute = node.Attributes().Where(x => !x.IsNamespaceDeclaration).ElementAt(int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
                                if (parts[0] == "remove-attribute")
                                    attribute.Remove();
                                else
                                    attribute.Value = "ZZZ";
                                break;
                        }
                        var mutatedBytes = System.Text.Encoding.UTF8.GetBytes(doc.ToString());
                        XDocument candidateReport;
                        try
                        {
                            candidateReport = engine.Evaluate(mutatedBytes, sourcePath);
                        }
                        catch (Exception ex) { Console.WriteLine("Discovery candidate not evaluable: " + name + " / " + index + " / " + operation + " / " + ex.GetType().Name); continue; }
                        if (candidateReport.Root?.Name != svrl + "schematron-output")
                            throw new Exception("Invalid discovery SVRL");
                        foreach (var assertion in candidateReport.Descendants(svrl + "failed-assert"))
                        {
                            var id = (string?)assertion.Attribute("id");
                            if (id == null || string.Equals((string?)assertion.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase) || !pending.Remove(id))
                                continue;
                            var record = System.Text.Json.JsonSerializer.Serialize(new
                            {
                                syntax,
                                fixture = name,
                                fixture_sha256 = fixtureHash,
                                source = Path.GetFileName(sourcePath),
                                sha256 = sourceHash,
                                rule_id = id,
                                element_index = index,
                                operation,
                                mutated_xml_base64 = Convert.ToBase64String(mutatedBytes),
                                outcome = "candidate-needs-review"
                            });
                            File.AppendAllText(discoveryPath, record + Environment.NewLine);
                        }
                    }
                }
                Console.WriteLine("All-rule discovery " + name + ": " + (ruleIds.Length - pending.Count) + " candidate rules; unresolved: " + string.Join(",", pending.OrderBy(x => x, StringComparer.Ordinal)));
            }

            // Issue #5: use the pinned EN16931 stylesheet, not a synthetic tax formula.
            if (expected == "valid" && (name == "CII_example1.xml" || name == "BIS3_Invoice_positive.XML"))
            {
                using var input = new MemoryStream(bytes, false);
                using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var original = XDocument.Load(reader);
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                var isCii = syntax == "cii";
                var taxAmounts = isCii
                 ? original.Descendants(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "ApplicableTradeTax").Elements(ram + "CalculatedAmount").ToArray()
                 : original.Root!.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").Elements(cbc + "TaxAmount").ToArray();
                if (taxAmounts.Length == 0)
                    throw new Exception("No VAT breakdown in official fixture: " + name);
                for (int index = 0; index < taxAmounts.Length; index++)
                    foreach (var delta in new[] { -1m, 0m, 1m })
                    {
                        var doc = new XDocument(original);
                        var amounts = isCii
                         ? doc.Descendants(ram + "ApplicableHeaderTradeSettlement").Elements(ram + "ApplicableTradeTax").Elements(ram + "CalculatedAmount").ToArray()
                         : doc.Root!.Elements(cac + "TaxTotal").Elements(cac + "TaxSubtotal").Elements(cbc + "TaxAmount").ToArray();
                        var amount = amounts[index];
                        amount.Value = System.Xml.XmlConvert.ToString(System.Xml.XmlConvert.ToDecimal(amount.Value) + delta);
                        var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                        if (mutated.Root?.Name != svrl + "schematron-output")
                            throw new Exception("Invalid VAT mutation SVRL");
                        var errors = mutated.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (delta == 0m ? errors.Length != 0 : !errors.Any(x => (string?)x.Attribute("id") == "BR-CO-14"))
                            throw new Exception("VAT mutation expectation failed: " + name + "; " + string.Join(",", errors.Select(x => (string?)x.Attribute("id"))));
                        if (delta != 0m)
                            Evidence("BR-CO-14", "VAT breakdown " + index + " / " + delta);
                        Console.WriteLine("Official VAT mutation " + name + ": " + index + " / " + delta);
                    }
            }
            // Document totals: perturb BT-109 and BT-112 independently on valid upstream invoices.
            if (expected == "valid" && (name == "CII_example1.xml" || name == "BIS3_Invoice_positive.XML"))
            {
                using var input = new MemoryStream(bytes, false);
                using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var original = XDocument.Load(reader);
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                foreach (var (ciiName, ublName, rule) in new[] { ("TaxBasisTotalAmount", "TaxExclusiveAmount", "BR-CO-13"), ("GrandTotalAmount", "TaxInclusiveAmount", "BR-CO-15") })
                    foreach (var delta in new[] { -1m, 1m })
                    {
                        var doc = new XDocument(original);
                        var amount = syntax == "cii"
                         ? doc.Descendants(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Elements(ram + ciiName).Single()
                         : doc.Root!.Element(cac + "LegalMonetaryTotal")!.Element(cbc + ublName)!;
                        amount.Value = XmlConvert.ToString(XmlConvert.ToDecimal(amount.Value) + delta);
                        var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                        if (mutated.Root?.Name != svrl + "schematron-output" || !mutated.Descendants(svrl + "failed-assert").Any(x => (string?)x.Attribute("id") == rule && !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)))
                            throw new Exception("Expected official total rule " + rule + " for " + name);
                        Evidence(rule, "document total / " + delta);
                        Console.WriteLine("Official total mutation " + name + ": " + rule + " / " + delta);
                    }
            }
            // Six independent business-term mutations using the official UBL rules (#5).
            if (name == "BIS3_Invoice_positive.XML" && expected == "valid")
            {
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                (string Label, string Rule, Action<XElement> Change)[] probes = [
                 ("missing issue date","BR-03",root=>root.Element(cbc+"IssueDate")!.Remove()),
     ("missing invoice type","BR-04",root=>root.Element(cbc+"InvoiceTypeCode")!.Remove()),
     ("missing seller name","BR-06",root=>root.Element(cac+"AccountingSupplierParty")!.Element(cac+"Party")!.Element(cac+"PartyLegalEntity")!.Element(cbc+"RegistrationName")!.Remove()),
     ("missing buyer name","BR-07",root=>root.Element(cac+"AccountingCustomerParty")!.Element(cac+"Party")!.Element(cac+"PartyLegalEntity")!.Element(cbc+"RegistrationName")!.Remove()),
     ("negative item net price","BR-27",root=>root.Element(cac+"InvoiceLine")!.Element(cac+"Price")!.Element(cbc+"PriceAmount")!.Value="-1"),
     ("missing line quantity","BR-22",root=>root.Element(cac+"InvoiceLine")!.Element(cbc+"InvoicedQuantity")!.Remove())
                ];
                foreach (var probe in probes)
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    probe.Change(doc.Root!);
                    Console.WriteLine("START official mutation: " + probe.Label + " / " + probe.Rule);
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output")
                        throw new Exception("Invalid mutation SVRL: " + probe.Label);
                    var errors = mutated.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (!errors.Any(x => (string?)x.Attribute("id") == probe.Rule))
                        throw new Exception("Expected " + probe.Rule + " for " + probe.Label + "; actual: " + string.Join(",", errors.Select(x => (string?)x.Attribute("id"))));
                    Evidence(probe.Rule, probe.Label);
                    Console.WriteLine("PASS official mutation: " + probe.Label);
                }
            }
            // Credit note and exemption probes based on the official EN16931 example (#5).
            if (name == "ubl-tc434-creditnote1.xml" && expected == "valid")
            {
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XElement Category(XElement root) => root.Element(cac + "TaxTotal")!.Element(cac + "TaxSubtotal")!.Element(cac + "TaxCategory")!;
                XElement Total(XElement root) => root.Element(cac + "LegalMonetaryTotal")!;
                XElement Line(XElement root) => root.Element(cac + "CreditNoteLine")!;
                (string Label, string Rule, Action<XElement> Change)[] probes = [
                 ("missing credit note identifier","BR-02",root=>root.Element(cbc+"ID")!.Remove()),
     ("missing credit note type","BR-04",root=>root.Element(cbc+"CreditNoteTypeCode")!.Remove()),
     ("missing exemption reason","BR-E-10",root=>Category(root).Element(cbc+"TaxExemptionReason")!.Remove()),
     ("nonzero exempt VAT amount","BR-E-09",root=>root.Element(cac+"TaxTotal")!.Element(cac+"TaxSubtotal")!.Element(cbc+"TaxAmount")!.Value="1.00"),
     ("inconsistent credit note line total","BR-CO-10",root=>Total(root).Element(cbc+"LineExtensionAmount")!.Value="102.11"),
     ("missing credited quantity","BR-22",root=>Line(root).Element(cbc+"CreditedQuantity")!.Remove()),
     ("negative credit note item price","BR-27",root=>Line(root).Element(cac+"Price")!.Element(cbc+"PriceAmount")!.Value="-1"),
     ("inconsistent credit note payable amount","BR-CO-16",root=>Total(root).Element(cbc+"PayableAmount")!.Value="102.11")
                ];
                foreach (var probe in probes)
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    probe.Change(doc.Root!);
                    Console.WriteLine("START credit note mutation: " + probe.Label);
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output")
                        throw new Exception("Invalid credit note SVRL");
                    var errors = mutated.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (!errors.Any(x => (string?)x.Attribute("id") == probe.Rule))
                        throw new Exception("Expected " + probe.Rule + " for " + probe.Label + "; actual: " + string.Join(",", errors.Select(x => (string?)x.Attribute("id"))));
                    Evidence(probe.Rule, probe.Label);
                    Console.WriteLine("PASS credit note mutation: " + probe.Label);
                }
            }
            // CII mandatory business terms: mirror the official UBL probes without synthetic rules.
            if (name == "CII_example1.xml" && expected == "valid")
            {
                XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XElement Header(XElement root) => root.Element(rsm + "ExchangedDocument")!;
                XElement Agreement(XElement root) => root.Element(rsm + "SupplyChainTradeTransaction")!.Element(ram + "ApplicableHeaderTradeAgreement")!;
                XElement Line(XElement root) => root.Element(rsm + "SupplyChainTradeTransaction")!.Elements(ram + "IncludedSupplyChainTradeLineItem").First();
                (string Label, string Rule, Action<XElement> Change)[] probes = [
                 ("missing CII issue date","BR-03",root=>Header(root).Element(ram+"IssueDateTime")!.Remove()),
     ("missing CII invoice type","BR-04",root=>Header(root).Element(ram+"TypeCode")!.Remove()),
     ("missing CII seller name","BR-06",root=>Agreement(root).Element(ram+"SellerTradeParty")!.Element(ram+"Name")!.Remove()),
     ("missing CII buyer name","BR-07",root=>Agreement(root).Element(ram+"BuyerTradeParty")!.Element(ram+"Name")!.Remove()),
     ("missing CII seller country","BR-09",root=>Agreement(root).Element(ram+"SellerTradeParty")!.Element(ram+"PostalTradeAddress")!.Element(ram+"CountryID")!.Remove()),
     ("missing CII buyer country","BR-11",root=>Agreement(root).Element(ram+"BuyerTradeParty")!.Element(ram+"PostalTradeAddress")!.Element(ram+"CountryID")!.Remove()),
     ("negative CII net price","BR-27",root=>Line(root).Element(ram+"SpecifiedLineTradeAgreement")!.Element(ram+"NetPriceProductTradePrice")!.Element(ram+"ChargeAmount")!.Value="-1"),
     ("missing CII line quantity","BR-22",root=>Line(root).Element(ram+"SpecifiedLineTradeDelivery")!.Element(ram+"BilledQuantity")!.Remove())
                ];
                foreach (var probe in probes)
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    probe.Change(doc.Root!);
                    Console.WriteLine("START CII business mutation: " + probe.Label);
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output")
                        throw new Exception("Invalid CII mutation SVRL");
                    var errors = mutated.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (!errors.Any(x => (string?)x.Attribute("id") == probe.Rule))
                        throw new Exception("Expected " + probe.Rule + " for " + probe.Label + "; actual: " + string.Join(",", errors.Select(x => (string?)x.Attribute("id"))));
                    Evidence(probe.Rule, probe.Label);
                    Console.WriteLine("PASS CII business mutation: " + probe.Label);
                }
            }
            // Mandatory header terms on every pinned valid fixture, including credit notes.
            if (expected == "valid")
            {
                XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                bool cii = syntax == "cii";
                foreach (var (rule, label) in new[] { ("BR-05", "invoice currency"), ("BR-08", "seller postal address"), ("BR-10", "buyer postal address") })
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    var root = doc.Root!;
                    XElement? term;
                    if (rule == "BR-05")
                        term = cii ? root.Descendants(ram + "ApplicableHeaderTradeSettlement").Single().Element(ram + "InvoiceCurrencyCode") : root.Element(cbc + "DocumentCurrencyCode");
                    else
                    {
                        bool seller = rule == "BR-08";
                        term = cii ? root.Descendants(ram + "ApplicableHeaderTradeAgreement").Single().Element(ram + (seller ? "SellerTradeParty" : "BuyerTradeParty"))?.Element(ram + "PostalTradeAddress") :
                         root.Element(cac + (seller ? "AccountingSupplierParty" : "AccountingCustomerParty"))?.Element(cac + "Party")?.Element(cac + "PostalAddress");
                    }
                    if (term == null)
                        throw new Exception("Missing baseline " + label + " in " + name);
                    term.Remove();
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output" || !mutated.Descendants(svrl + "failed-assert").Any(x => (string?)x.Attribute("id") == rule && !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)))
                        throw new Exception("Expected " + rule + " for missing " + label + " in " + name);
                    Evidence(rule, "missing " + label);
                    Console.WriteLine("PASS mandatory header mutation: " + name + " / " + rule);
                }
            }
            // Decimal precision: deliberately exceed the two-decimal limit without rounding.
            if (expected == "valid")
            {
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                foreach (var (ciiTerm, ublTerm, rule) in new[]{
     ("LineTotalAmount","LineExtensionAmount","BR-DEC-09"),
     ("TaxBasisTotalAmount","TaxExclusiveAmount","BR-DEC-12"),
     ("GrandTotalAmount","TaxInclusiveAmount","BR-DEC-14"),
     ("DuePayableAmount","PayableAmount","BR-DEC-18")
    })
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    var amount = syntax == "cii"
                     ? doc.Descendants(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single().Element(ram + ciiTerm)
                     : doc.Root!.Element(cac + "LegalMonetaryTotal")!.Element(cbc + ublTerm);
                    if (amount == null)
                        throw new Exception("Missing decimal baseline " + rule + " / " + name);
                    amount.Value = XmlConvert.ToString(decimal.Round(XmlConvert.ToDecimal(amount.Value), 2) + 0.001m);
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output" || !mutated.Descendants(svrl + "failed-assert").Any(x => (string?)x.Attribute("id") == rule && !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)))
                        throw new Exception("Expected precision rule " + rule + " / " + name);
                    Evidence(rule, "three decimal places");
                    Console.WriteLine("PASS official precision mutation: " + name + " / " + rule);
                }
            }
            // Mandatory totals and quantity units, including credit notes.
            if (expected == "valid")
            {
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                foreach (var (ciiTerm, ublTerm, rule) in new[]{
     ("TaxBasisTotalAmount","TaxExclusiveAmount","BR-13"),
     ("GrandTotalAmount","TaxInclusiveAmount","BR-14"),
     ("DuePayableAmount","PayableAmount","BR-15")
    })
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    var terms = syntax == "cii"
                     ? doc.Descendants(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single().Elements(ram + ciiTerm).ToArray()
                     : doc.Root!.Element(cac + "LegalMonetaryTotal")!.Elements(cbc + ublTerm).ToArray();
                    if (terms.Length == 0)
                        throw new Exception("Missing mandatory total in baseline: " + name + " / " + rule);
                    foreach (var term in terms)
                        term.Remove();
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output" || !mutated.Descendants(svrl + "failed-assert").Any(x => (string?)x.Attribute("id") == rule && !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)))
                        throw new Exception("Expected mandatory total rule " + rule + " / " + name);
                    Evidence(rule, "missing mandatory total");
                }
                using var unitInput = new MemoryStream(bytes, false);
                using var unitReader = XmlReader.Create(unitInput, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var unitDoc = XDocument.Load(unitReader);
                var quantity = syntax == "cii" ? unitDoc.Descendants(ram + "BilledQuantity").First() : unitDoc.Descendants().First(x => x.Name == cbc + "InvoicedQuantity" || x.Name == cbc + "CreditedQuantity");
                if (quantity.Attribute("unitCode") == null)
                    throw new Exception("Missing baseline quantity unit: " + name);
                quantity.Attribute("unitCode")!.Remove();
                var unitReport = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(unitDoc.ToString()), Path.Combine(extracted, sheet));
                if (unitReport.Root?.Name != svrl + "schematron-output" || !unitReport.Descendants(svrl + "failed-assert").Any(x => (string?)x.Attribute("id") == "BR-23" && !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)))
                    throw new Exception("Expected BR-23 for missing quantity unit: " + name);
                Evidence("BR-23", "missing quantity unit");
            }
            // Test mandatory line terms on both invoice syntaxes and on UBL credit notes.
            if (expected == "valid")
            {
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                bool cii = syntax == "cii";
                foreach (var (ciiParent, ciiTerm, ublParent, ublTerm, rule) in new[]{
     ("AssociatedDocumentLineDocument","LineID","","ID","BR-21"),
     ("SpecifiedTradeProduct","Name","Item","Name","BR-25"),
     ("SpecifiedTradeSettlementLineMonetarySummation","LineTotalAmount","","LineExtensionAmount","BR-24")
    })
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    var line = cii ? doc.Descendants(ram + "IncludedSupplyChainTradeLineItem").First() :
                     doc.Root!.Elements().First(x => x.Name == cac + "InvoiceLine" || x.Name == cac + "CreditNoteLine");
                    var term = cii ? line.Descendants(ram + ciiParent).Single().Element(ram + ciiTerm) :
                     (ublParent == "" ? line : line.Element(cac + ublParent)!).Element(cbc + ublTerm);
                    if (term == null)
                        throw new Exception("Missing baseline term " + rule + " in " + name);
                    term.Remove();
                    Console.WriteLine("START official line mutation: " + name + " / " + rule);
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output")
                        throw new Exception("Invalid line mutation SVRL");
                    var errors = mutated.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (!errors.Any(x => (string?)x.Attribute("id") == rule))
                        throw new Exception("Expected " + rule + " for " + name + "; actual: " + string.Join(",", errors.Select(x => (string?)x.Attribute("id"))));
                    Evidence(rule, "missing line term");
                    Console.WriteLine("PASS official line mutation: " + name + " / " + rule);
                }
            }
            // Monetary precision and reconciliation across all pinned valid fixtures (#5).
            if (expected == "valid")
            {
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                foreach (var (ciiTerm, ublTerm, rule) in new[]{
     ("LineTotalAmount","LineExtensionAmount","BR-CO-10"),
     ("GrandTotalAmount","TaxInclusiveAmount","BR-CO-15"),
     ("DuePayableAmount","PayableAmount","BR-CO-16")
    })
                    foreach (var delta in new[] { -2m, 2m })
                    {
                        using var input = new MemoryStream(bytes, false);
                        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                        var doc = XDocument.Load(reader);
                        var amount = syntax == "cii"
                         ? doc.Descendants(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single().Element(ram + ciiTerm)!
                         : doc.Root!.Element(cac + "LegalMonetaryTotal")!.Element(cbc + ublTerm)!;
                        amount.Value = XmlConvert.ToString(XmlConvert.ToDecimal(amount.Value) + delta);
                        Console.WriteLine("START reconciliation mutation: " + name + " / " + rule + " / " + delta);
                        var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                        if (mutated.Root?.Name != svrl + "schematron-output")
                            throw new Exception("Invalid reconciliation SVRL");
                        var errors = mutated.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (!errors.Any(x => (string?)x.Attribute("id") == rule))
                            throw new Exception("Expected " + rule + " for " + name + "; actual: " + string.Join(",", errors.Select(x => (string?)x.Attribute("id"))));
                        Evidence(rule, "reconciliation / " + delta);
                        Console.WriteLine("PASS reconciliation mutation: " + name + " / " + rule + " / " + delta);
                    }
            }
            // Document allowances, charges and billing periods (official EN16931 model rules).
            if (name == "BIS3_Invoice_positive.XML" && expected == "valid")
            {
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                void CheckMutation(string label, string rule, Action<XElement> change)
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    change(doc.Root!);
                    Console.WriteLine("START official edge mutation: " + label);
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output")
                        throw new Exception("Invalid edge mutation SVRL");
                    var errors = mutated.Descendants(svrl + "failed-assert").Where(x => !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (!errors.Any(x => (string?)x.Attribute("id") == rule))
                        throw new Exception("Expected " + rule + " for " + label + "; actual: " + string.Join(",", errors.Select(x => (string?)x.Attribute("id"))));
                    Evidence(rule, label);
                    Console.WriteLine("PASS official edge mutation: " + label + " / " + rule);
                }
                foreach (bool charge in new[] { false, true })
                {
                    foreach (var (field, rule) in new[]{
      ("amount",charge?"BR-36":"BR-31"),
      ("category",charge?"BR-37":"BR-32"),
      ("reason",charge?"BR-38":"BR-33")
     })
                    {
                        CheckMutation((charge ? "charge " : "allowance ") + field, rule, root =>
                        {
                            var entry = new XElement(cac + "AllowanceCharge", new XElement(cbc + "ChargeIndicator", charge ? "true" : "false"));
                            if (field != "reason")
                                entry.Add(new XElement(cbc + "AllowanceChargeReason", "Test adjustment"));
                            if (field != "amount")
                                entry.Add(new XElement(cbc + "Amount", new XAttribute("currencyID", "DKK"), "10.00"));
                            if (field != "category")
                                entry.Add(new XElement(cac + "TaxCategory", new XElement(cbc + "ID", "S"), new XElement(cbc + "Percent", "25"), new XElement(cac + "TaxScheme", new XElement(cbc + "ID", "VAT"))));
                            root.Element(cac + "TaxTotal")!.AddBeforeSelf(entry);
                        });
                    }
                    CheckMutation(charge ? "charge total mismatch" : "allowance total mismatch", charge ? "BR-CO-12" : "BR-CO-11", root =>
                    {
                        var total = root.Element(cac + "LegalMonetaryTotal")!;
                        total.Element(cbc + "TaxInclusiveAmount")!.AddAfterSelf(new XElement(cbc + (charge ? "ChargeTotalAmount" : "AllowanceTotalAmount"), new XAttribute("currencyID", "DKK"), "10.00"));
                    });
                }
                CheckMutation("reversed document period", "BR-29", root => root.Element(cac + "InvoicePeriod")!.Element(cbc + "EndDate")!.Value = "2018-08-31");
                CheckMutation("reversed line period", "BR-30", root => root.Element(cac + "InvoiceLine")!.Element(cac + "InvoicePeriod")!.Element(cbc + "EndDate")!.Value = "2018-08-31");
            }
            // Negative conformance probes derived from the pinned official CII example.
            // These are local mutations, not upstream negative fixtures.
            if (name == "CII_example1.xml")
            {
                XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
                XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
                foreach (var (label, rule) in new[] { ("missing invoice ID", "BR-02"), ("invalid document currency", "BR-CL-04"), ("inconsistent payable amount", "BR-CO-16") })
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    if (label == "missing invoice ID")
                        doc.Root!.Element(rsm + "ExchangedDocument")!.Element(ram + "ID")!.Remove();
                    else if (label == "invalid document currency")
                        doc.Descendants(ram + "InvoiceCurrencyCode").Single().Value = "ZZZ";
                    else
                        doc.Descendants(ram + "DuePayableAmount").Single().Value = "0.00";
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output" || !mutated.Descendants(svrl + "failed-assert").Any(x => (string?)x.Attribute("id") == rule && !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)))
                        throw new Exception("Expected fatal CII rule " + rule + " for mutation " + label);
                    Evidence(rule, label);
                    Console.WriteLine("CII conformance mutation " + label + ": " + rule);
                }
            }
            if (name == "BIS3_Invoice_positive.XML")
            {
                XNamespace cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                foreach (var (label, rule) in new[] { ("missing invoice ID", "BR-02"), ("invalid document currency", "BR-CL-04"), ("invalid amount currency", "BR-CL-03"), ("invalid tax currency", "BR-CL-05"), ("invalid country code", "BR-CL-14"), ("invalid unit code", "BR-CL-23"), ("inconsistent payable amount", "BR-CO-16") })
                {
                    using var input = new MemoryStream(bytes, false);
                    using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var doc = XDocument.Load(reader);
                    if (label == "missing invoice ID")
                        doc.Root!.Element(cbc + "ID")!.Remove();
                    else if (label == "invalid document currency")
                        doc.Root!.Element(cbc + "DocumentCurrencyCode")!.Value = "ZZZ";
                    else if (label == "invalid amount currency")
                        doc.Root!.Element(cac + "LegalMonetaryTotal")!.Element(cbc + "PayableAmount")!.SetAttributeValue("currencyID", "ZZZ");
                    else if (label == "invalid tax currency")
                        doc.Root!.Element(cbc + "DocumentCurrencyCode")!.AddAfterSelf(new XElement(cbc + "TaxCurrencyCode", "ZZZ"));
                    else if (label == "invalid country code")
                        doc.Descendants(cac + "Country").First().Element(cbc + "IdentificationCode")!.Value = "ZZ";
                    else if (label == "invalid unit code")
                        doc.Descendants(cbc + "InvoicedQuantity").First().SetAttributeValue("unitCode", "ZZZZ");
                    else
                        doc.Root!.Element(cac + "LegalMonetaryTotal")!.Element(cbc + "PayableAmount")!.Value = "0.00";
                    var mutated = engine.Evaluate(System.Text.Encoding.UTF8.GetBytes(doc.ToString()), Path.Combine(extracted, sheet));
                    if (mutated.Root?.Name != svrl + "schematron-output" || !mutated.Descendants(svrl + "failed-assert").Any(x => (string?)x.Attribute("id") == rule && !string.Equals((string?)x.Attribute("flag"), "warning", StringComparison.OrdinalIgnoreCase)))
                        throw new Exception("Expected fatal rule " + rule + " for mutation " + label);
                    Evidence(rule, label);
                    Console.WriteLine("Official mutation " + label + ": " + rule);
                }
            }
        }
    }
}
