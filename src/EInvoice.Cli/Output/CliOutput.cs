using System.Text.Json;
using System.Security.Cryptography;
using EInvoice.Validation;

internal static class CliOutput
{
    internal static int Usage(int exitCode = 64)
    {
        var output = exitCode == 0 ? Console.Out : Console.Error;
        output.WriteLine("Usage:");
        output.WriteLine("  einvoice countries [country or ISO code] [--json]");
        output.WriteLine("  einvoice oioubl <oioubl-package> from-json <input> <output> --sellerHouse=12 --buyerHouse=7");
        output.WriteLine("  einvoice switzerland - <from-json|pdf|read|validate|render> <input> [output] [--language=de]");
        output.WriteLine("  Regional commands: Peppol BIS Billing (use countries for ISO codes and package routes)");
        foreach (var group in NationalOptions.RegionNames.Order(StringComparer.Ordinal).Chunk(6))
            output.WriteLine("    " + string.Join(", ", group));
        output.WriteLine("  einvoice <region> <peppol-package> <validate|from-json|from-xml|json|ubl|cii> <input> [output] [--allow-lossy]");
        output.WriteLine("  einvoice <italy|hungary|romania|spain|austria> <schema-directory> <validate|from-json|from-xml|json|ubl|cii> <input> [output] [--allow-lossy] [--key=value]");
        output.WriteLine("  einvoice poland <schema-directory> <validate|from-json|from-xml|json|ubl|cii|credit-note|send|inbox|status|list|download|upo> <input-or-ids> [output] [--allow-lossy]");
        output.WriteLine("  einvoice inspect <invoice.xml> [--large-input]");
        output.WriteLine("  einvoice edifact-read <invoice|order|raw> <source.edi>");
        output.WriteLine("  einvoice edifact-directory-check <D96A|D22A> <directory.zip> <source.edi> [--external <list.json> <sha256>]...");
        output.WriteLine("  einvoice edifact-eancom-check <source.edi>");
        output.WriteLine("  einvoice edifact-write <invoice|order|raw> <request.json> <output.edi>");
        output.WriteLine("  einvoice edifact-from-xml <source.xml> <envelope.json> <output.edi> [--allow-lossy]");
        output.WriteLine("  einvoice edifact-to-xml <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.edi> <output.xml> [--allow-lossy]");
        output.WriteLine("  einvoice convert <UblInvoice|UblCreditNote|CrossIndustryInvoice> <source.xml> <output.xml> [--allow-lossy] [--large-input]");
        output.WriteLine("  einvoice validate <rule-package-root> <rule-version> <invoice.xml> [--large-input] [--manifest-sha256=SHA256] [--explain-amounts] [--language=de|en]");
        output.WriteLine("  einvoice issue-xml <rule-package-root> <rule-version> <invoice.json|-> <output.xml|->");
        output.WriteLine("  einvoice issue-pdf <rule-package-root> <rule-version> <invoice.json|-> <output.pdf|-> <profile> <icc> <font> <qpdf> <verapdf> <work-directory> [--culture=NAME] [--design=Classic|Modern|Compact]");
        output.WriteLine("  einvoice issue-existing-pdf <rule-package-root> <rule-version> <invoice.json|-> <source.pdf> <output.pdf|-> <profile> <icc> <ghostscript> <qpdf> <verapdf> <pdftotext> <work-directory>");
        output.WriteLine("  einvoice embed-pdf <rule-package-root> <rule-version> <invoice.json|-> <template.pdf> <output.pdf|-> <profile> <qpdf> <verapdf> <work-directory>");
        output.WriteLine("  einvoice issue-xml-batch <rule-package-root> <rule-version> <batch.json|-> <output.json|-> [--large-input]");
        output.WriteLine("  einvoice compare-pdf <invoice.pdf|-> <culture> <qpdf> <verapdf> <pdftotext> <work-directory> [3a|3b|3u] [factur-x|germany]");
        output.WriteLine("  einvoice extract-pdf <invoice.pdf|-> <invoice.xml|-> <qpdf> <verapdf> <work-directory> [3a|3b|3u] [factur-x|germany]");
        output.WriteLine("  einvoice render-html <xml|pdf> <input|-> <output.html|-> [culture] [3a|3b|3u] [factur-x|germany]");
        output.WriteLine("  einvoice setup|update <cache> <bundle.zip|https-url> <sha256> <runtime-profile> [...]");
        output.WriteLine("  einvoice rollback <cache>");
        output.WriteLine("  einvoice doctor <rule-package-root|cache>");
        output.WriteLine("  einvoice validate <cache> <invoice.xml> [--version=VERSION]");
        output.WriteLine("  einvoice provision-offline <bundle.zip> <sha256> <new-destination>");
        output.WriteLine("  einvoice offline <installed-assets> <profile-relative-path> <work-directory> <command> [arguments...]");
        output.WriteLine("  einvoice kosit <java> <jar> -s <configuration.zip> -o <directory> <invoice.xml>");
        output.WriteLine("  einvoice repair <package> <invoice.xml> [source-sha256 manifest-sha256 change-ids new-output.xml]");
        output.WriteLine("  einvoice compare-portfolio <old> <new> <file-list> <output> [parallelism max-rejections max-severity-changes max-additions]");
        output.WriteLine("  einvoice compare-rules <old-package-root> <new-package-root> [--human] <invoice.xml> [more invoices...]");
        output.WriteLine("  einvoice validate-signed <rule-package-root> <rule-version> <invoice.xml> <public-key.pem> <signature-file>");
        output.WriteLine("  einvoice france-1.4-invoice <package> <invoice.xml> <--manifest-sha256=SHA256 | --public-key=PEM --signature=FILE> [--payment-date=YYYY-MM-DD] [--context=PATH]");
        output.WriteLine("  einvoice france-cdar-1.5-check <message.xml> <--public-platform|--other-recipient>");
        output.WriteLine("  einvoice france-cdar-1.4 <prepared-package> <message.xml> [--invoice-evidence=PATH] [--transport-evidence=PATH] [--anomaly-evidence=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--reason-lists=PATH --reason-lists-sha256=SHA256] [--transition-evidence=PATH --transition-policy=PATH] [--party-policy=PATH]");
        output.WriteLine("  einvoice france-cdar-reporting-periods <message.xml> <periods.json>");
        output.WriteLine("  einvoice france-reporting-1.5-create <10.1|10.2|10.3|10.4> <request.json> <report.xml> [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
        output.WriteLine("  einvoice france-reporting-1.5-check <report.xml> [--control-date=YYYY-MM-DD]");
        output.WriteLine("  einvoice france-transaction-reporting-1.5-check <report.xml> [--control-date=YYYY-MM-DD]");
        output.WriteLine("  einvoice france-transaction-reporting-1.5-composite <report.xml> --control-date=YYYY-MM-DD <--seller-declaration|--other-declaration> [--prior-identities=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--tax-currencies=PATH] [--vat-options=PATH] [--delivery-context=PATH] [--source-profiles=PATH] [--registration-context=PATH] [--invoice-context=PATH] [--foreign-context=PATH] [--declarant-context=PATH] [--eco-note-context=PATH] [--numbering-context=PATH] [--timestamp-context=PATH] [--creation-context=PATH] [--transmission-history=PATH] [--public-platform-context=PATH] [--margin-context=PATH] [--legal-fields-context=PATH] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
        output.WriteLine("  einvoice france-payment-reporting-1.5-check <report.xml> --control-date=YYYY-MM-DD");
        output.WriteLine("  einvoice france-reporting-1.4-transmission-check <report.xml>");
        output.WriteLine("  einvoice france-reporting-1.4-package <bundle-dir> <report.xml> [--payment-currencies=PATH] [--tax-currencies=PATH] [--invoice-context=PATH] [--vat-options=PATH] [--control-date=YYYY-MM-DD] [--declarant-context=PATH] [--registration-context=PATH] [--invoice-history=PATH] [--transmission-history=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--eco-note-context=PATH] [--legal-fields-context=PATH] [--delivery-context=PATH] [--delivery-date-context=PATH] [--time-basis-context=PATH] [--creation-context=PATH] [--foreign-context=PATH] [--margin-context=PATH] [--numbering-context=PATH] [--business-context=PATH]");
        output.WriteLine("  einvoice france-payment-reporting-1.5-composite <report.xml> --control-date=YYYY-MM-DD [--tax-currencies=PATH] [--declarant-context=PATH] [--timestamp-context=PATH] [--creation-context=PATH] [--transmission-history=PATH] [--public-platform-context=PATH] [--codelists=PATH --codelists-sha256=SHA256] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
        output.WriteLine("  einvoice france-invoice-1.5-amounts <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-identity <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-identity-key <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-extensions <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-dates <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-notes <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-text-limits <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-cardinality <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-payable <invoice.xml>");
        output.WriteLine("  France directory evidence may include --seller-legal-siren=SIREN and --buyer-legal-siren=SIREN.");
        output.WriteLine("  einvoice france-invoice-1.5-extended-totals <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-group-totals <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-credit-reference <invoice.xml>");
        output.WriteLine("  einvoice france-invoice-1.5-correction <invoice.xml> [--evidence=PATH]");
        output.WriteLine("  The france-1.5-invoice command also accepts --correction-evidence=PATH.");
        output.WriteLine("  einvoice france-invoice-1.5-group-structure <invoice.xml>");
        output.WriteLine("  einvoice france-bidirectional-1.5-view <invoice.xml> [--group-gross=PATH] [--large-input]");
        output.WriteLine("  einvoice france-invoice-1.5-check <invoice.xml> <--b2c-international|--other-processing> [--seller-listed|--seller-not-listed]");
        output.WriteLine("  einvoice france-multiseller-1.5-check <invoice.xml> [--group-gross=PATH]");
        output.WriteLine("  einvoice france-grouped-invoice-to-report-1.5 <invoice.xml> <context.json> [--source-schema=DIR --source-schema-sha256=SHA256] [--target-schema=DIR --target-schema-sha256=SHA256]");
        output.WriteLine("  einvoice france-invoice-to-report-1.5 <invoice.xml> <context.json> [--source-schema=DIR --source-schema-sha256=SHA256] [--target-schema=DIR --target-schema-sha256=SHA256]");
        output.WriteLine("  einvoice france-chorus-pro-1.5-check <invoice.xml> <--directory-listed|--directory-not-listed|--directory-unknown> [--directory-evidence=<json>] [--buyer-siren=<siren>] [--large-input]");
        output.WriteLine("  einvoice france-multiseller-1.5-view <invoice.xml> [--group-gross=PATH] [--large-input]");
        output.WriteLine("  einvoice france-1.5-invoice <package> <invoice.xml> <--b2c-international|--other-processing> [--large-input] [--b2b|--not-b2b] [--expect-statuses|--no-statuses] [--seller-siren-active|--seller-siren-inactive|--seller-directory-evidence=PATH] [--buyer-siren-active|--buyer-siren-inactive|--buyer-directory-evidence=PATH] [--seller-listed|--seller-not-listed] [--seller-franchise|--seller-not-franchise] [--chorus-pro [--buyer-listed|--buyer-not-listed] [--chorus-buyer-siren=SIREN] [--chorus-directory=PATH]] [--codelists=PATH --codelists-sha256=SHA256] [--group-gross=PATH] [--note-meanings=PATH | --note-meanings-evidence=PATH] [--required-note-content=PATH | --required-note-content-evidence=PATH] [--business-context=PATH] [--delivery-sirens=PATH] [--currency-precision=CODE:DIGITS] [--currency-precision-list=PATH --currency-precision-sha256=SHA256] [--vat-inclusive-lines=PATH] [--price-change-evidence=PATH] [--adjustment-meaning-evidence=PATH] [--effective-price-evidence=PATH] [--typed-price-vat-evidence=PATH] [--vat-breakdown-evidence=PATH] [--vat-inclusive-adjustments=PATH] [--vat-inclusive-total=PATH] [--accounting-vat-evidence=PATH] [--vat-category-evidence=PATH] [--card-date-evidence=PATH] [--invoice-date=YYYY-MM-DD] [--validation-date=YYYY-MM-DD] [--actual-payment-date=YYYY-MM-DD] [--duplicate|--not-duplicate] [--manifest-sha256=SHA256 | --public-key=PEM --signature=FILE] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
        output.WriteLine("  einvoice france-1.5-cdar <historical-package> <message.xml> <--public-platform|--other-recipient> [--large-input] [--file=NAME] [--sbdh=ID] [--transport-evidence=PATH] [--seller-id=ID|--seller-ids=PATH] [--invoice-dates=PATH] [--invoice-evidence=PATH] [--reporting-periods=PATH] [--status-subject=SUBJECT] [--reference-context=PATH] [--platform-context=PATH] [--sender-public-platform|--sender-not-public-platform] [--reason-evidence=PATH] [--timestamp-cet|--timestamp-not-cet|--status-time-cet|--status-time-not-cet] [--status-time-context=PATH] [--transition-evidence=PATH --transition-policy=PATH] [--paris-timestamps=PATH] [--b2g|--not-b2g] [--codelists=PATH --codelists-sha256=SHA256] [--rejected-emission|--rejected-reception] [--manifest-sha256=SHA256 | --public-key=PEM --signature=FILE] [--schema=DIR --schema-sha256=SHA256 [--schema-date=YYYY-MM-DD]]");
        output.WriteLine("  einvoice france-schema-check <schema-package> <descriptor-sha256> <document.xml> [--large-input]");
        output.WriteLine("  einvoice france-codelist-check <descriptor.json> <descriptor-sha256> <document.xml> [--rejected-emission|--rejected-reception]");
        output.WriteLine("  einvoice rules-sign <rule-package-root> <private-key.pem> <signature-file>");
        output.WriteLine("  einvoice rules-verify <rule-package-root> <public-key.pem> <signature-file>");
        output.WriteLine("  einvoice rules-init-state <scope> <new-journal-file>");
        return exitCode;
    }

    internal static bool IsIssuanceCommand(string[] arguments) => CliOperation.Describe(arguments).IssuesFile;

    internal static int IssuanceUsage()
    {
        Console.Error.WriteLine(JsonSerializer.Serialize(new { outcome = "incomplete", error = "usage", message = "Invalid issuance arguments; see --help for command syntax." }));
        return 64;
    }

    internal static string SafeText(string? value) => new((value ?? "-").Select(c => char.IsControl(c) ? ' ' : c).ToArray());

    internal static string Outcome(Result result) => result.Outcome;
    internal static int ValidationExit(Result result) => result.Outcome switch { "valid" => 0, "rejected" => 2, _ => 3 };
}
