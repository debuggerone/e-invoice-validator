// Validate serialized documents against the official UBL schemas loaded in CI.

using System.Xml.Linq;
using System.Xml.Schema;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.Official;

internal static class UblWriterSchemaCases
{
    internal static void Run(string kosit, RuleAssetManifest manifest)
    {
        foreach (var (kind, fixture) in new[]
        {
            ("Invoice", "invoice/invoice.xml"),
            ("CreditNote", "creditnote/creditnote.xml")
        })
        {
            var schemas = VerifiedSchemaLoader.Load(kosit, manifest,
                $"resources/ubl/2.1/xsd/maindoc/UBL-{kind}-2.1.xsd",
                ["resources/ubl/2.1/xsd/common/UBL-xmldsig-core-schema-2.1.xsd"],
                ["resources/ubl/2.1/xsd/common/UBL-xmldsig-core-schema-2.1.xsd"]);
            var source = File.ReadAllBytes(Path.Combine("resources/validation-rules/tests/conformance/peppol/3.0.22", fixture));
            var parsed = InvoiceXml.Read(source);
            if (!parsed.Succeeded || parsed.Document is null)
                throw new Exception($"Could not parse {kind} fixture");
            var document = parsed.Document with
            {
                TaxPointDate = new DateOnly(2019, 9, 22),
                Note = "Tax point date ordering",
                TenderReference = "TENDER-1",
                ContractReference = "CONTRACT-1",
                InvoicedObjectId = "OBJECT-1",
                ProjectReference = "PROJECT-1"
            };
            var xml = InvoiceXml.Write(document);
            var errors = new List<string>();
            using var stream = new MemoryStream(xml);
            XDocument.Load(stream).Validate(schemas, (_, args) => errors.Add(args.Message));
            if (errors.Count != 0)
                throw new Exception($"Serialized {kind} failed official UBL XSD: {string.Join("; ", errors)}");
            if (kind == "CreditNote")
            {
                // Prove the exact regression is rejected by the official schema.
                XNamespace cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
                using var invalidStream = new MemoryStream(xml);
                var invalid = XDocument.Load(invalidStream);
                var originator = invalid.Root!.Element(cac + "OriginatorDocumentReference")!;
                originator.Remove();
                invalid.Root.Element(cac + "ContractDocumentReference")!.AddBeforeSelf(originator);
                var negativeErrors = new List<string>();
                invalid.Validate(schemas, (_, args) => negativeErrors.Add(args.Message));
                if (negativeErrors.Count == 0)
                    throw new Exception("Official UBL CreditNote XSD accepted the original invalid reference order");
            }
            var replay = InvoiceXml.Read(xml);
            if (!replay.Succeeded || replay.Document?.TaxPointDate != document.TaxPointDate || replay.Document?.Note != document.Note ||
                replay.Document?.TenderReference != document.TenderReference || replay.Document?.ContractReference != document.ContractReference ||
                replay.Document?.InvoicedObjectId != document.InvoicedObjectId || replay.Document?.ProjectReference != document.ProjectReference)
                throw new Exception($"Serialized {kind} lost modeled fields");
            Console.WriteLine($"PASS official UBL XSD for serialized {kind} with tax point date");
        }
    }
}
