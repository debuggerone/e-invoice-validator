// Checks diagnostic mapping, limits and failure handling during validation.

using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using System.Text;
using EInvoice.Validation;
namespace SmokeCases.Diagnostics;

internal static class Cases
{
    private sealed class Stub(Func<string, XDocument> evaluate) : ISchematron
    {
        public XDocument Evaluate(byte[] xml, string sheet) => evaluate(sheet);
    }
    internal static int Run(Action<bool, string> check)
    {
        static bool Within(Result result, DiagnosticLimits limits)
        {
            var fields = result.Issues.SelectMany(i => new[] { i.Stage, i.Severity, i.Message, i.Rule, i.Location, i.Test }).Where(f => f is not null).ToArray();
            return result.Issues.Count <= limits.MaxCount && fields.All(f => f!.Length <= limits.MaxFieldCharacters) && fields.Sum(f => (long)f!.Length) <= limits.MaxTotalCharacters;
        }
        var schemas = new XmlSchemaSet { XmlResolver = null };
        using (var r = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>""")))
            schemas.Add(null, r);
        var xml = System.Text.Encoding.UTF8.GetBytes("<invoice>1</invoice>");
        const string empty = """<svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl"/>""";
        const string report = """<svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><svrl:failed-assert id="R1" location="/invoice" test="false()" flag="warning"><svrl:text>Warning</svrl:text></svrl:failed-assert></svrl:schematron-output>""";
        var validator = new Validator(new Stub(s => XDocument.Parse(s == "first" ? empty : report)));
        var result = validator.Validate(xml, schemas, ["first", "second"]);
        var issue = result.Issues.Single();
        check(result.IsValid, "Diagnostics warning remains valid");
        check(issue.Rule == "R1", "Diagnostics rule ID");
        check(issue.Location == "/invoice", "Diagnostics XPath");
        check(issue.Test == "false()", "Diagnostics expression");
        check(issue.StylesheetIndex == 1, "Diagnostics stylesheet index");
        // Official XRechnung uses information for non-blocking business-rule messages.
        foreach (var (attribute, level, expected, valid) in new (string, string, string, bool)[] {
   ("flag","information","information",true), ("flag","info","information",true),
   ("role","information","information",true), ("flag","warn","warning",true),
   ("flag","fatal","error",false), ("flag","unknown","error",false)
  })
        {
            var severityReport = $"<svrl:schematron-output xmlns:svrl='http://purl.oclc.org/dsdl/svrl'><svrl:failed-assert id='R2' {attribute}='{level}'><svrl:text>Diagnostic</svrl:text></svrl:failed-assert></svrl:schematron-output>";
            var actual = new Validator(new Stub(_ => XDocument.Parse(severityReport))).Validate(xml, schemas, ["first"]);
            check(actual.Complete && actual.IsValid == valid && actual.Issues.Single().Severity == expected, "Diagnostics severity " + attribute + "=" + level);
        }
        string? telemetryOutcome = null;
        var measurements = new List<string>();
        using (var activityListener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == ValidationTelemetry.InstrumentationName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllData,
            ActivityStopped = activity => telemetryOutcome = activity.GetTagItem("validation.outcome") as string
        })
        using (var meterListener = new System.Diagnostics.Metrics.MeterListener())
        {
            System.Diagnostics.ActivitySource.AddActivityListener(activityListener);
            meterListener.InstrumentPublished = (instrument, listener) => { if (instrument.Meter.Name == ValidationTelemetry.InstrumentationName) listener.EnableMeasurementEvents(instrument); };
            meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, state) => measurements.Add(instrument.Name));
            meterListener.SetMeasurementEventCallback<double>((instrument, value, tags, state) => measurements.Add(instrument.Name));
            meterListener.Start();
            var observed = validator.Validate(xml, schemas, ["first"]);
            check(observed.Complete && telemetryOutcome == "valid" && measurements.Contains("einvoice.validation.results") && measurements.Contains("einvoice.validation.duration"), "Optional telemetry records bounded outcome and duration");
        }
        var bad = new Validator(new Stub(_ => throw new IOException("private path"))).Validate(xml, schemas, ["first"]);
        check(!bad.IsValid && !bad.Complete && bad.Outcome == "incomplete", "Diagnostics failed execution incomplete");
        check(bad.Issues.Single().StylesheetIndex == 0 && !bad.Issues.Single().Message.Contains("private path"), "Diagnostics execution context without path");
        var malformed = new Validator(new Stub(_ => XDocument.Parse("<wrong/>"))).Validate(xml, schemas, ["first"]);
        check(!malformed.Complete && malformed.Issues.Single().StylesheetIndex == 0, "Diagnostics invalid SVRL");
        var invalid = validator.Validate(System.Text.Encoding.UTF8.GetBytes("<invoice>abc</invoice>"), schemas, ["first"]);
        check(invalid.Outcome == "rejected" && invalid.Issues.Any(i => i.Stage == "xsd" && i.Line > 0 && i.Column > 0), "Diagnostics schema coordinates and rejection outcome");
        var broken = validator.Validate(System.Text.Encoding.UTF8.GetBytes("<invoice>"), schemas, ["first"]);
        check(broken.Issues.Any(i => i.Stage == "xml" && i.Line > 0 && i.Column > 0), "Diagnostics XML coordinates");
        // Each parallel caller owns its schema set; the shared validator must not mix diagnostics.
        var parallelValidator = new Validator(new Stub(_ => XDocument.Parse(empty)));
        var outcomes = new bool[64];
        Parallel.For(0, outcomes.Length, i =>
        {
            var localSchemas = new XmlSchemaSet { XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>""")))
                localSchemas.Add(null, reader);
            localSchemas.Compile();
            var valid = i % 2 == 0;
            var bytes = System.Text.Encoding.UTF8.GetBytes(valid ? "<invoice>1</invoice>" : "<invoice>abc</invoice>");
            var actual = parallelValidator.Validate(bytes, localSchemas, ["first"]);
            outcomes[i] = valid ? actual.IsValid && actual.Complete && actual.Issues.Count == 0
                              : !actual.IsValid && !actual.Complete && actual.Issues.Any(x => x.Stage == "xsd");
        });
        check(outcomes.All(x => x), "Parallel validation isolates per-document diagnostics");
        // A registry shares its compiled schemas across requests, unlike the test above.
        var sharedSchemas = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:decimal"/></xs:schema>""")))
            sharedSchemas.Add(null, reader);
        var sharedOutcomes = new bool[64];
        Parallel.For(0, sharedOutcomes.Length, i =>
        {
            var valid = i % 2 == 0;
            var actual = parallelValidator.Validate(System.Text.Encoding.UTF8.GetBytes(valid ? "<invoice>1</invoice>" : "<invoice>bad</invoice>"), sharedSchemas, ["first"]);
            sharedOutcomes[i] = valid ? actual.IsValid && actual.Complete : !actual.IsValid && !actual.Complete;
        });
        check(sharedOutcomes.All(x => x), "Parallel validation supports a shared schema set");
        var atLimitReport = new XDocument(new XElement(XName.Get("schematron-output", "http://purl.oclc.org/dsdl/svrl"),
         Enumerable.Range(0, 1000).Select(_ => new XElement(XName.Get("failed-assert", "http://purl.oclc.org/dsdl/svrl"), new XAttribute("flag", "warning")))));
        var atLimit = new Validator(new Stub(_ => atLimitReport)).Validate(xml, schemas, ["first"]);
        check(atLimit.Complete && atLimit.IsValid && atLimit.Issues.Count == 1000, "Exact diagnostic limit remains complete");
        var noisyReport = new XDocument(new XElement(XName.Get("schematron-output", "http://purl.oclc.org/dsdl/svrl"),
         Enumerable.Range(0, 1001).Select(_ => new XElement(XName.Get("failed-assert", "http://purl.oclc.org/dsdl/svrl")))));
        var noisy = new Validator(new Stub(_ => noisyReport)).Validate(xml, schemas, ["first"]);
        check(!noisy.Complete && !noisy.IsValid && noisy.Issues.Count == 1000 && noisy.Issues.Last().Message == "Diagnostic limit exceeded" && Within(noisy, new()), "Excessive rule diagnostics fail closed within the hard budget");
        var longFieldReport = XDocument.Parse("<svrl:schematron-output xmlns:svrl='http://purl.oclc.org/dsdl/svrl'><svrl:failed-assert flag='warning'><svrl:text>0123456789</svrl:text></svrl:failed-assert></svrl:schematron-output>");
        var longField = new Validator(new Stub(_ => longFieldReport), new DiagnosticLimits(MaxFieldCharacters: 9)).Validate(xml, schemas, ["first"]);
        check(!longField.Complete && !longField.IsValid && Within(longField, new DiagnosticLimits(MaxFieldCharacters: 9)), "Long diagnostic fails closed within its field budget");
        var aggregate = new Validator(new Stub(_ => noisyReport), new DiagnosticLimits(MaxTotalCharacters: 100)).Validate(xml, schemas, ["first"]);
        check(!aggregate.Complete && !aggregate.IsValid && Within(aggregate, new DiagnosticLimits(MaxTotalCharacters: 100)), "Aggregate diagnostics fail closed within their character budget");
        var customCount = new Validator(new Stub(_ => noisyReport), new DiagnosticLimits(MaxCount: 2)).Validate(xml, schemas, ["first"]);
        check(!customCount.Complete && !customCount.IsValid && customCount.Issues.Count == 2 && Within(customCount, new DiagnosticLimits(MaxCount: 2)), "Configured diagnostic count fails closed");
        var limitedFailure = new Validator(new Stub(sheet => sheet == "first" ? XDocument.Parse(report) : throw new IOException()), new DiagnosticLimits(MaxCount: 1))
         .Validate(xml, schemas, ["first", "second"]);
        check(!limitedFailure.Complete && limitedFailure.Issues.Count == 1 && limitedFailure.Issues.Last().Message == "Diagnostic limit exceeded",
         "Rule execution errors respect an exhausted diagnostic count");
        var limitedInvalidReport = new Validator(new Stub(sheet => XDocument.Parse(sheet == "first" ? report : "<wrong/>")), new DiagnosticLimits(MaxCount: 1))
         .Validate(xml, schemas, ["first", "second"]);
        check(!limitedInvalidReport.Complete && limitedInvalidReport.Issues.Count == 1 && limitedInvalidReport.Issues.Last().Message == "Diagnostic limit exceeded",
         "Invalid report errors respect an exhausted diagnostic count");
        var limitedConfiguration = new Validator(new Stub(_ => XDocument.Parse(empty)), new DiagnosticLimits(MaxFieldCharacters: 4))
         .Validate(xml, new XmlSchemaSet(), ["first"]);
        check(!limitedConfiguration.Complete && limitedConfiguration.Issues.Count == 0 && Within(limitedConfiguration, new DiagnosticLimits(MaxFieldCharacters: 4)),
         "Configuration errors respect diagnostic field limits");
        var limitedRuleFailure = new Validator(new Stub(_ => throw new IOException()), new DiagnosticLimits(MaxTotalCharacters: 10))
         .Validate(xml, schemas, ["first"]);
        check(!limitedRuleFailure.Complete && limitedRuleFailure.Issues.Count == 0 && Within(limitedRuleFailure, new DiagnosticLimits(MaxTotalCharacters: 10)),
         "Rule execution errors respect aggregate diagnostic limits");
        var smallWarning = XDocument.Parse("<svrl:schematron-output xmlns:svrl='http://purl.oclc.org/dsdl/svrl'><svrl:failed-assert flag='warning'/></svrl:schematron-output>");
        var tinyBudget = new DiagnosticLimits(MaxCount: 1, MaxTotalCharacters: 17);
        var retained = new Validator(new Stub(sheet => sheet == "first" ? smallWarning : throw new IOException()), tinyBudget).Validate(xml, schemas, ["first", "second"]);
        check(!retained.Complete && !retained.IsValid && retained.Issues.Count == 1 && retained.Issues[0].Severity == "warning" && Within(retained, tinyBudget),
         "A limit marker that cannot fit leaves the retained warning and incomplete flag");
        var repeatedSchemas = new XmlSchemaSet { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice"><xs:complexType><xs:sequence><xs:element name="item" type="xs:int" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element></xs:schema>""")))
            repeatedSchemas.Add(null, reader);
        var repeated = System.Text.Encoding.UTF8.GetBytes("<invoice>" + string.Concat(Enumerable.Repeat("<item>bad</item>", 1001)) + "</invoice>");
        var repeatedResult = parallelValidator.Validate(repeated, repeatedSchemas, ["first"]);
        check(!repeatedResult.Complete && repeatedResult.Issues.Last().Message == "Diagnostic limit exceeded", "Excessive XSD diagnostics fail closed");
        var temp = Path.Combine("var", "tests", "saxon-security-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var excessiveSheet = Path.GetFullPath(Path.Combine(temp, "excessive.xsl"));
            File.WriteAllText(excessiveSheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:for-each select="1 to 1001"><svrl:failed-assert flag="warning"><svrl:text>warning</svrl:text></svrl:failed-assert></xsl:for-each></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            var excessiveSaxon = new Validator(new SaxonSchematron()).Validate(xml, schemas, [excessiveSheet]);
            check(!excessiveSaxon.Complete && !excessiveSaxon.IsValid && excessiveSaxon.Issues.Last().Message == "Diagnostic limit exceeded", "Saxon warning flood fails closed");
            var boundedSaxon = new Validator(new SaxonSchematron(128)).Validate(xml, schemas, [excessiveSheet]);
            check(!boundedSaxon.Complete && !boundedSaxon.IsValid && boundedSaxon.Issues.Any(i => i.Stage == "schematron"), "SVRL byte limit fails closed");
            var emptyReportSheet = Path.GetFullPath(Path.Combine(temp, "empty-report.xsl"));
            File.WriteAllText(emptyReportSheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>""");
            var emptyReport = new Validator(new SaxonSchematron()).Validate(xml, schemas, [emptyReportSheet]);
            check(emptyReport.Complete && emptyReport.IsValid && emptyReport.Issues.Count == 0, "Empty SVRL reports no findings, not rule coverage");
            var malformedSheet = Path.GetFullPath(Path.Combine(temp, "malformed.xsl"));
            File.WriteAllText(malformedSheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"><wrong/></xsl:template></xsl:stylesheet>""");
            var malformedSaxon = new Validator(new SaxonSchematron()).Validate(xml, schemas, [malformedSheet]);
            check(!malformedSaxon.Complete && !malformedSaxon.IsValid, "Saxon invalid report fails closed");
            var secret = Path.GetFullPath(Path.Combine(temp, "secret.txt"));
            File.WriteAllText(secret, "private-marker");
            var sheet = Path.Combine(temp, "external.xsl");
            var uri = System.Security.SecurityElement.Escape(new Uri(secret).AbsoluteUri);
            File.WriteAllText(sheet, $"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><svrl:failed-assert><svrl:text><xsl:value-of select="unparsed-text('{uri}')"/></svrl:text></svrl:failed-assert></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            var blocked = new Validator(new SaxonSchematron()).Validate(xml, schemas, [sheet]);
            check(!blocked.Complete && !blocked.IsValid && blocked.Issues.All(i => !i.Message.Contains("private-marker")), "Stylesheet cannot read external file");
            var collectionSheet = Path.GetFullPath(Path.Combine(temp, "collection.xsl"));
            var directoryUri = System.Security.SecurityElement.Escape(new Uri(Path.GetFullPath(temp) + Path.DirectorySeparatorChar).AbsoluteUri);
            File.WriteAllText(collectionSheet, $"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:value-of select="count(uri-collection('{directoryUri}'))"/></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            var collectionBlocked = new Validator(new SaxonSchematron()).Validate(xml, schemas, [collectionSheet]);
            check(!collectionBlocked.Complete && !collectionBlocked.IsValid, "Stylesheet directory collections are rejected");
            // Dynamic function lookup is rejected before stylesheet compilation.
            var dynamicSheet = Path.GetFullPath(Path.Combine(temp, "dynamic-resource.xsl"));
            var expression = $"function-lookup(QName('http://www.w3.org/2005/xpath-functions','unparsed-text'), 1)('{new Uri(secret).AbsoluteUri}')";
            File.WriteAllText(dynamicSheet, $"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><svrl:failed-assert><svrl:text><xsl:value-of select="{System.Security.SecurityElement.Escape(expression)}"/></svrl:text></svrl:failed-assert></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            var dynamicResult = new Validator(new SaxonSchematron()).Validate(xml, schemas, [dynamicSheet]);
            check(!dynamicResult.Complete && dynamicResult.Issues.All(i => !i.Message.Contains("private-marker")), "Dynamic function lookup cannot read undeclared text");
            var outputFile = Path.GetFullPath(Path.Combine(temp, "secondary-output.xml"));
            var outputSheet = Path.Combine(temp, "secondary.xsl");
            var outputUri = System.Security.SecurityElement.Escape(new Uri(outputFile).AbsoluteUri);
            File.WriteAllText(outputSheet, $"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"><xsl:result-document href="{outputUri}"><leak/></xsl:result-document><out/></xsl:template></xsl:stylesheet>""");
            var outputResult = new Validator(new SaxonSchematron()).Validate(xml, schemas, [outputSheet]);
            check(!outputResult.Complete && !File.Exists(outputFile), "Secondary result cannot write a file");
            var nestedSheet = Path.Combine(temp, "nested-transform.xsl");
            var inner = $"<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:template match=\"/\"><out><xsl:value-of select=\"unparsed-text(&quot;{new Uri(secret).AbsoluteUri}&quot;)\"/></out></xsl:template></xsl:stylesheet>";
            // The inner stylesheet is a string in XPath, not a loaded asset.
            var nestedExpression = $"transform(map{{'stylesheet-text': '{inner}', 'source-node': /}})?output";
            File.WriteAllText(nestedSheet, $"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><svrl:failed-assert><svrl:text><xsl:value-of select="{System.Security.SecurityElement.Escape(nestedExpression)}"/></svrl:text></svrl:failed-assert></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            var nestedResult = new Validator(new SaxonSchematron()).Validate(xml, schemas, [nestedSheet]);
            check(!nestedResult.Complete && nestedResult.Issues.All(i => !i.Message.Contains("private-marker")), "Nested transform cannot read undeclared text");
            var nestedOutputFile = Path.GetFullPath(Path.Combine(temp, "nested-output.xml"));
            var nestedOutputUri = new Uri(nestedOutputFile).AbsoluteUri;
            var innerOutput = $"<xsl:stylesheet version=\"3.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:template match=\"/\"><xsl:result-document href=\"{nestedOutputUri}\"><leak/></xsl:result-document><out/></xsl:template></xsl:stylesheet>";
            var nestedOutputExpression = $"transform(map{{'stylesheet-text': '{innerOutput}', 'source-node': /, 'delivery-format': 'serialized'}})?output";
            var nestedOutputSheet = Path.Combine(temp, "nested-output.xsl");
            File.WriteAllText(nestedOutputSheet, $"""<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:value-of select="{System.Security.SecurityElement.Escape(nestedOutputExpression)}"/></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            try
            {
                new SaxonSchematron().Evaluate(xml, nestedOutputSheet);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            check(!File.Exists(nestedOutputFile), "Nested transform cannot write a secondary output file");
            var codes = Path.GetFullPath(Path.Combine(temp, "codes.xml"));
            File.WriteAllText(codes, "<codes><code>ok</code></codes>");
            var allowed = Path.GetFullPath(Path.Combine(temp, "allowed.xsl"));
            File.WriteAllText(allowed, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:if test="doc('codes.xml')/codes/code != 'ok'"><svrl:failed-assert id="CODE"/></xsl:if></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            string Hash(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            var assets = new Dictionary<string, string> { [new Uri(allowed).AbsoluteUri] = Hash(allowed), [new Uri(codes).AbsoluteUri] = Hash(codes) };
            var streamingSheet = Path.GetFullPath(Path.Combine(temp, "diagnostics.xsl"));
            File.WriteAllText(streamingSheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><svrl:fired-rule context="invoice"/><svrl:failed-assert id="FIRST" flag="warning"><svrl:text>One <b>two</b></svrl:text></svrl:failed-assert><svrl:successful-report id="NEXT" role="info">Three</svrl:successful-report></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            var streamingEngine = new SaxonSchematron();
            var rawReport = streamingEngine.Evaluate(xml, streamingSheet);
            var allIssues = new Validator(new Stub(_ => rawReport)).Validate(xml, schemas, [streamingSheet]);
            var streamed = new Validator(streamingEngine).Validate(xml, schemas, [streamingSheet]);
            check(rawReport.Descendants(XName.Get("fired-rule", "http://purl.oclc.org/dsdl/svrl")).Any() &&
                  streamed.Complete && streamed.Issues.Count == 2 && streamed.Issues.SequenceEqual(allIssues.Issues),
                  "Streaming SVRL diagnostics preserve adjacent findings, mixed text, severity and order");
            var verifiedEngine = new SaxonSchematron();
            verifiedEngine.Prewarm(allowed, assets);
            var good = verifiedEngine.Evaluate(xml, allowed, assets);
            check(!good.Descendants(XName.Get("failed-assert", "http://purl.oclc.org/dsdl/svrl")).Any(), "Verified stylesheet dependency resolves");
            var querySheet = Path.GetFullPath(Path.Combine(temp, "query-resource.xsl"));
            File.WriteAllText(querySheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"><out><xsl:value-of select="doc('codes.xml?x=1')"/></out></xsl:template></xsl:stylesheet>""");
            var queryAssets = new Dictionary<string, string> { [new Uri(querySheet).AbsoluteUri] = Hash(querySheet), [new Uri(codes).AbsoluteUri] = Hash(codes) };
            bool queryRejected = false;
            try
            {
                verifiedEngine.Evaluate(xml, querySheet, queryAssets);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { queryRejected = true; }
            check(queryRejected, "Declared resource does not authorize URI query variants");
            // Confirm the same verified text asset is usable without dynamic function
            // lookup, then verify that lookup and nested compilation fail closed.
            var textAllowedSheet = Path.GetFullPath(Path.Combine(temp, "text-allowed.xsl"));
            File.WriteAllText(textAllowedSheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"><out><xsl:value-of select="unparsed-text('codes.xml')"/></out></xsl:template></xsl:stylesheet>""");
            var textAssets = new Dictionary<string, string> { [new Uri(textAllowedSheet).AbsoluteUri] = Hash(textAllowedSheet), [new Uri(codes).AbsoluteUri] = Hash(codes) };
            check(verifiedEngine.Evaluate(xml, textAllowedSheet, textAssets).Root?.Value.Contains("<code>ok</code>") == true, "Text function resolves a declared asset");
            var encodedTextSheet = Path.GetFullPath(Path.Combine(temp, "encoded-text-allowed.xsl"));
            File.WriteAllText(encodedTextSheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"><out><xsl:value-of select="unparsed-text('codes.xml', 'UTF-8')"/></out></xsl:template></xsl:stylesheet>""");
            var encodedTextAssets = new Dictionary<string, string> { [new Uri(encodedTextSheet).AbsoluteUri] = Hash(encodedTextSheet), [new Uri(codes).AbsoluteUri] = Hash(codes) };
            check(verifiedEngine.Evaluate(xml, encodedTextSheet, encodedTextAssets).Root?.Value.Contains("<code>ok</code>") == true, "Declared text resolves with explicit encoding");
            var escapedLookup = Path.GetFullPath(Path.Combine(temp, "escaped-lookup.xsl"));
            File.WriteAllText(escapedLookup, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"><out><xsl:value-of select="function-&#108;ookup(QName('http://www.w3.org/2005/xpath-functions','concat'), 2)('a','b')"/></out></xsl:template></xsl:stylesheet>""");
            bool escapedLookupRejected = false;
            try
            {
                verifiedEngine.Evaluate(xml, escapedLookup);
            }
            catch (InvalidDataException) { escapedLookupRejected = true; }
            check(escapedLookupRejected, "Character references cannot bypass the dynamic function restriction");
            var splitTextSheet = Path.GetFullPath(Path.Combine(temp, "split-text.xsl"));
            File.WriteAllText(splitTextSheet, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" expand-text="yes"><xsl:template match="/"><out>{trans<![CDATA[form]]>(map{})}</out></xsl:template></xsl:stylesheet>""");
            bool splitTextRejected = false;
            try
            {
                verifiedEngine.Evaluate(xml, splitTextSheet);
            }
            catch (InvalidDataException) { splitTextRejected = true; }
            check(splitTextRejected, "CDATA boundaries cannot split prohibited names in expanded text");
            // Public snapshots can be mutated by their callers and must never use the
            // package-owned identity shortcut used by registry validation.
            var mutablePath = Path.GetFullPath(Path.Combine(temp, "mutable-snapshot.xsl"));
            var mutableOne = """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"><out>one</out></xsl:template></xsl:stylesheet>""";
            var mutableTwo = mutableOne.Replace(">one<", ">two<", StringComparison.Ordinal);
            var mutableBytes = System.Text.Encoding.UTF8.GetBytes(mutableOne);
            var publicSnapshot = new Dictionary<string, byte[]> { [new Uri(mutablePath).AbsoluteUri] = mutableBytes };
            check(verifiedEngine.EvaluateSnapshot(xml, mutablePath, publicSnapshot).Root?.Value == "one", "Public snapshot starts with caller bytes");
            System.Text.Encoding.UTF8.GetBytes(mutableTwo).CopyTo(mutableBytes, 0);
            check(verifiedEngine.EvaluateSnapshot(xml, mutablePath, publicSnapshot).Root?.Value == "two", "Public snapshot mutation cannot reuse stale compilation");
            var parallelReports = new bool[32];
            Parallel.For(0, parallelReports.Length, i =>
            {
                var parallelReport = verifiedEngine.Evaluate(System.Text.Encoding.UTF8.GetBytes("<invoice>" + i + "</invoice>"), allowed, assets);
                parallelReports[i] = parallelReport.Root?.Name == XName.Get("schematron-output", "http://purl.oclc.org/dsdl/svrl") && !parallelReport.Descendants(XName.Get("failed-assert", "http://purl.oclc.org/dsdl/svrl")).Any();
            });
            check(parallelReports.All(x => x), "Concurrent cached stylesheet executions isolate state");
            SaxonSchematron.InvalidateCache();
            check(verifiedEngine.Evaluate(xml, allowed, assets).Root?.Name == XName.Get("schematron-output", "http://purl.oclc.org/dsdl/svrl"), "Invalidated stylesheet recompiles");
            var batchEngine = SaxonSchematron.ForVerifiedBatch();
            batchEngine.Prewarm(allowed, assets);
            File.WriteAllText(codes, "<codes><code>modified</code></codes>");
            check(!batchEngine.Evaluate(xml, allowed, assets).Descendants(XName.Get("failed-assert", "http://purl.oclc.org/dsdl/svrl")).Any(), "Verified batch retains its immutable dependency snapshot");
            bool rejected = false;
            try
            {
                verifiedEngine.Evaluate(xml, allowed, assets);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { rejected = true; }
            check(rejected, "Modified stylesheet dependency is rejected");
            SaxonSchematron.InvalidateCache();
            rejected = false;
            try
            {
                batchEngine.Evaluate(xml, allowed, assets);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { rejected = true; }
            check(rejected, "Batch invalidation forces dependency verification");
            var include = Path.GetFullPath(Path.Combine(temp, "included.xsl"));
            File.WriteAllText(include, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template name="check"/></xsl:stylesheet>""");
            var includeMain = Path.GetFullPath(Path.Combine(temp, "include-main.xsl"));
            File.WriteAllText(includeMain, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:include href="included.xsl"/><xsl:template match="/"><svrl:schematron-output><xsl:call-template name="check"/></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            var includedAssets = new Dictionary<string, string> { [new Uri(includeMain).AbsoluteUri] = Hash(includeMain), [new Uri(include).AbsoluteUri] = Hash(include) };
            check(verifiedEngine.Evaluate(xml, includeMain, includedAssets).Root?.Name == XName.Get("schematron-output", "http://purl.oclc.org/dsdl/svrl"), "Verified stylesheet include resolves");
            var forbiddenInclude = Path.GetFullPath(Path.Combine(temp, "forbidden-include.xsl"));
            File.WriteAllText(forbiddenInclude, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template name="check"><xsl:value-of select="function-lookup(QName('http://www.w3.org/2005/xpath-functions','concat'),2)('a','b')"/></xsl:template></xsl:stylesheet>""");
            File.WriteAllText(includeMain, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:include href="forbidden-include.xsl"/><xsl:template match="/"><out><xsl:call-template name="check"/></out></xsl:template></xsl:stylesheet>""");
            var forbiddenAssets = new Dictionary<string, string> { [new Uri(includeMain).AbsoluteUri] = Hash(includeMain), [new Uri(forbiddenInclude).AbsoluteUri] = Hash(forbiddenInclude) };
            bool forbiddenIncludeRejected = false;
            try
            {
                verifiedEngine.Evaluate(xml, includeMain, forbiddenAssets);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { forbiddenIncludeRejected = true; }
            check(forbiddenIncludeRejected, "Verified imported modules cannot bypass dynamic function restrictions");
            File.WriteAllText(includeMain, """<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:include href="included.xsl"/><xsl:template match="/"><svrl:schematron-output><xsl:call-template name="check"/></svrl:schematron-output></xsl:template></xsl:stylesheet>""");
            includedAssets.Remove(new Uri(include).AbsoluteUri);
            rejected = false;
            try
            {
                verifiedEngine.Evaluate(xml, includeMain, includedAssets);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { rejected = true; }
            check(rejected, "Undeclared stylesheet include is rejected");
        }
        finally { Directory.Delete(temp, true); }
        return 39;
    }
}
