// Parses AS4 SOAP responses and faults.

using System;
using System.IO;
using System.Text;
using System.Xml;

namespace Peppol.Client;

/// <summary>Parses an already size-bounded SOAP response without DTD or external entities.
/// Does not verify signatures, ebMS signals or Peppol profile conformance.</summary>
public static class As4SoapResponseParser
{
    private const string Soap = "http://www.w3.org/2003/05/soap-envelope";

    public static XmlDocument Parse(byte[] bytes) => Parse(bytes, As4HttpResponseReader.DefaultMaxBytes);

    internal static XmlDocument Parse(byte[] bytes, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0 || bytes.Length > maxBytes)
            throw new InvalidDataException("SOAP response size outside permitted bounds");
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxBytes,
            MaxCharactersFromEntities = 0,
            IgnoreWhitespace = false
        };
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = XmlReader.Create(stream, settings);
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        document.Load(reader);
        if (document.DocumentType is not null)
            throw new InvalidDataException("SOAP response DOCTYPE is forbidden");
        if (document.DocumentElement?.LocalName != "Envelope" ||
            document.DocumentElement.NamespaceURI != Soap)
            throw new InvalidDataException("SOAP 1.2 Envelope required");
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("s", Soap);
        var headerCount = document.SelectNodes("/s:Envelope/s:Header", ns)?.Count ?? 0;
        if (headerCount == 0 && document.SelectNodes("/s:Envelope/*", ns)?.Count == 1 &&
            document.GetElementsByTagName("Body", Soap).Count == 1 && document.GetElementsByTagName("Header", Soap).Count == 0 &&
            FaultCode(document) is not null)
            return document;
        if (headerCount != 1 ||
            document.SelectNodes("/s:Envelope/s:Body", ns)?.Count != 1 ||
            document.GetElementsByTagName("Header", Soap).Count != 1 ||
            document.GetElementsByTagName("Body", Soap).Count != 1)
            throw new InvalidDataException("Exactly one SOAP Header and Body required");
        var children = document.DocumentElement.ChildNodes;
        var elements = new System.Collections.Generic.List<XmlElement>();
        foreach (XmlNode child in children)
            if (child is XmlElement element)
                elements.Add(element);
        if (elements.Count != 2 || elements[0].LocalName != "Header" ||
            elements[0].NamespaceURI != Soap || elements[1].LocalName != "Body" ||
            elements[1].NamespaceURI != Soap)
            throw new InvalidDataException("SOAP Header must precede Body without extra elements");
        return document;
    }
    internal static string? FaultCode(XmlDocument document)
    {
        var ns = new XmlNamespaceManager(document.NameTable);
        ns.AddNamespace("s", Soap);
        var fault = document.SelectSingleNode("/s:Envelope/s:Body/s:Fault", ns);
        if (fault is null)
            return null;
        var code = fault.SelectSingleNode("s:Code/s:Value", ns)?.InnerText;
        if (document.SelectNodes("/s:Envelope/s:Body/*", ns)?.Count != 1 || string.IsNullOrWhiteSpace(code) ||
            code.Length > 128 || code.Any(char.IsControl))
            throw new InvalidDataException("Malformed SOAP fault.");
        return code;
    }
}

public sealed class As4SoapFaultException(string faultCode, System.Net.HttpStatusCode status)
    : HttpRequestException("The remote SOAP endpoint returned a fault.", null, status)
{
    public string FaultCode { get; } = faultCode;
}
