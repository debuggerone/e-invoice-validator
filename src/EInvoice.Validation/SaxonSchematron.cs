using System.Xml;
using System.Xml.Linq;
using Saxon.Api;

namespace EInvoice.Validation;

/// <summary>Executes precompiled Schematron XSLT from trusted local rule assets only.</summary>
public sealed class SaxonSchematron : ISchematron
{
    private readonly Processor processor = new();
    private readonly object gate = new();

    public XDocument Evaluate(byte[] xml, string trustedStylesheet)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var path = Path.GetFullPath(trustedStylesheet);
        if (!File.Exists(path)) throw new FileNotFoundException("Rule stylesheet missing", path);
        lock (gate)
        {
            using var source = new MemoryStream(xml, writable: false);
            using var reader = XmlReader.Create(source, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000
            });
            var input = processor.NewDocumentBuilder().Build(reader);
            var transformer = processor.NewXsltCompiler().Compile(new Uri(path)).Load30();
            // ApplyTemplates does not set the global context used by stylesheet variables.
            transformer.GlobalContextItem = input;
            using var output = new MemoryStream();
            var serializer = processor.NewSerializer();
            serializer.OutputStream = output;
            transformer.ApplyTemplates(input, serializer);
            using var reportStream = new MemoryStream(output.ToArray(), writable: false);
            using var reportReader = XmlReader.Create(reportStream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 20_000_000
            });
            return XDocument.Load(reportReader);
        }
    }
}
