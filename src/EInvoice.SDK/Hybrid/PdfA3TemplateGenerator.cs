// Generates PDF/A-3 templates for hybrid invoices.

using System.Security.Cryptography;
using System.Text;

namespace EInvoice.SDK.Hybrid;

/// <summary>
/// Creates a minimal, blank PDF/A-3b candidate with a supplied RGB output profile and Factur-X
/// XMP placeholders. The output is a template, not a human-readable invoice, and must be checked
/// by an independent PDF/A validator before use. The caller must render the visible invoice.
/// </summary>
public static class PdfA3TemplateGenerator
{
    private const int MaxIccBytes = 4_000_000;

    /// <summary>Creates a template and returns it only after independent PDF/A validation succeeds.</summary>
    public static byte[] CreateValidated(byte[] rgbIccProfile, string invoiceProfile, IPdfAValidator validator)
    {
        ArgumentNullException.ThrowIfNull(validator);
        var template = Create(rgbIccProfile, invoiceProfile);
        var validation = validator.Validate(template);
        if (!validation.Complete || !validation.IsConformant)
            throw new InvalidDataException("Generated PDF/A template failed independent validation or validation was incomplete.");
        return template;
    }

    public static byte[] Create(byte[] rgbIccProfile, string invoiceProfile)
        => CreateWithContent(rgbIccProfile, invoiceProfile, Array.Empty<byte>());

    internal static byte[] CreateWithContent(byte[] rgbIccProfile, string invoiceProfile, byte[] pageContent)
        => CreateWithPages(rgbIccProfile, invoiceProfile, [pageContent]);

    internal static byte[] CreateWithPages(byte[] rgbIccProfile, string invoiceProfile, IReadOnlyList<byte[]> pages, EmbeddedTrueTypeFont? font = null)
    {
        ArgumentNullException.ThrowIfNull(rgbIccProfile);
        if (HybridProfiles.Guideline(invoiceProfile) is null)
            throw new ArgumentException("Unsupported Factur-X profile.", nameof(invoiceProfile));
        if (rgbIccProfile.Length is < 128 or > MaxIccBytes ||
            !rgbIccProfile.AsSpan(36, 4).SequenceEqual("acsp"u8) ||
            !rgbIccProfile.AsSpan(16, 4).SequenceEqual("RGB "u8))
            throw new ArgumentException("A bounded RGB ICC profile is required.", nameof(rgbIccProfile));
        var declaredLength = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(rgbIccProfile.AsSpan(0, 4));
        if (declaredLength != rgbIccProfile.Length)
            throw new ArgumentException("ICC profile length is inconsistent.", nameof(rgbIccProfile));
        var metadata = Encoding.UTF8.GetBytes(BuildXmp(invoiceProfile));
        using var pdf = new MemoryStream();
        if (pages.Count is < 1 or > 100)
            throw new ArgumentException("Between one and 100 pages are supported.", nameof(pages));
        var fontObject = 6 + 2 * pages.Count;
        var offsets = new long[fontObject + (font is null ? 0 : 6)];
        WriteAscii(pdf, "%PDF-1.7\n%");
        pdf.Write([0xe2, 0xe3, 0xcf, 0xd3, 0x0a]);
        Object(1, "<< /Type /Catalog /Pages 2 0 R /Metadata 3 0 R /OutputIntents [4 0 R] >>");
        Object(2, $"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{6 + i * 2} 0 R"))}] /Count {pages.Count} >>");
        StreamObject(3, "/Type /Metadata /Subtype /XML", metadata);
        Object(4, "<< /Type /OutputIntent /S /GTS_PDFA1 /OutputConditionIdentifier (Custom RGB) /DestOutputProfile 5 0 R >>");
        StreamObject(5, "/N 3 /Alternate /DeviceRGB", rgbIccProfile);
        for (var i = 0; i < pages.Count; i++)
        {
            var number = 6 + i * 2;
            var resources = font is null ? "<< >>" : $"<< /Font << /F1 {fontObject} 0 R >> >>";
            Object(number, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources {resources} /Contents {number + 1} 0 R >>");
            StreamObject(number + 1, "", pages[i]);
        }
        if (font is not null)
        {
            Object(fontObject, $"<< /Type /Font /Subtype /Type0 /BaseFont /InvoiceFont /Encoding /Identity-H /DescendantFonts [{fontObject + 1} 0 R] /ToUnicode {fontObject + 5} 0 R >>");
            Object(fontObject + 1, $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /InvoiceFont /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {fontObject + 2} 0 R /CIDToGIDMap {fontObject + 4} 0 R /DW 1000 /W [{font.Widths}] >>");
            Object(fontObject + 2, $"<< /Type /FontDescriptor /FontName /InvoiceFont /Flags 32 /FontBBox [{font.BoundingBox}] /ItalicAngle 0 /Ascent {font.Ascent} /Descent {font.Descent} /CapHeight {font.Ascent} /StemV 80 /FontFile2 {fontObject + 3} 0 R >>");
            StreamObject(fontObject + 3, $"/Length1 {font.Bytes.Length}", font.Bytes);
            StreamObject(fontObject + 4, "", font.CidToGidMap);
            StreamObject(fontObject + 5, "", font.ToUnicode);
        }
        var xref = pdf.Position;
        WriteAscii(pdf, $"xref\n0 {offsets.Length}\n0000000000 65535 f \n");
        for (var i = 1; i < offsets.Length; i++)
            WriteAscii(pdf, offsets[i].ToString("D10", System.Globalization.CultureInfo.InvariantCulture) + " 00000 n \n");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(rgbIccProfile);
        hash.AppendData(metadata);
        foreach (var page in pages)
            hash.AppendData(page);
        if (font is not null)
            hash.AppendData(font.Bytes);
        var id = Convert.ToHexString(hash.GetHashAndReset().AsSpan(0, 16));
        WriteAscii(pdf, $"trailer\n<< /Size {offsets.Length} /Root 1 0 R /ID [<{id}><{id}>] >>\nstartxref\n{xref.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n%%EOF\n");
        return pdf.ToArray();

        void Object(int number, string value)
        {
            offsets[number] = pdf.Position;
            WriteAscii(pdf, $"{number} 0 obj\n{value}\nendobj\n");
        }
        void StreamObject(int number, string dictionary, byte[] data)
        {
            offsets[number] = pdf.Position;
            WriteAscii(pdf, $"{number} 0 obj\n<< {dictionary} /Length {data.Length} >>\nstream\n");
            pdf.Write(data);
            WriteAscii(pdf, "\nendstream\nendobj\n");
        }
    }

    private static void WriteAscii(Stream output, string text) => output.Write(Encoding.ASCII.GetBytes(text));

    internal static string BuildXmp(string profile) => """
        <?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
        <x:xmpmeta xmlns:x="adobe:ns:meta/">
          <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/" pdfaid:part="3" pdfaid:conformance="B" />
            <rdf:Description rdf:about="" xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#" fx:DocumentType="INVOICE" fx:DocumentFileName="factur-x.xml" fx:Version="1.0" fx:ConformanceLevel="PROFILE_PLACEHOLDER" />
            <rdf:Description rdf:about="" xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
              <pdfaExtension:schemas><rdf:Bag><rdf:li rdf:parseType="Resource">
                <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>
                <pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>
                <pdfaSchema:prefix>fx</pdfaSchema:prefix>
                <pdfaSchema:property><rdf:Seq>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>DocumentType</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>Type of document</pdfaProperty:description></rdf:li>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>DocumentFileName</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>Embedded invoice file name</pdfaProperty:description></rdf:li>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>Version</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>Factur-X schema version</pdfaProperty:description></rdf:li>
                  <rdf:li rdf:parseType="Resource"><pdfaProperty:name>ConformanceLevel</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>Factur-X profile</pdfaProperty:description></rdf:li>
                </rdf:Seq></pdfaSchema:property>
              </rdf:li></rdf:Bag></pdfaExtension:schemas>
            </rdf:Description>
          </rdf:RDF>
        </x:xmpmeta>
        <?xpacket end="w"?>
        """.Replace("PROFILE_PLACEHOLDER", profile, StringComparison.Ordinal)
            .Replace("factur-x.xml", HybridProfiles.FileName(profile), StringComparison.Ordinal)
            .Replace("fx:Version=\"1.0\"", "fx:Version=\"" + HybridProfiles.Version(profile) + "\"", StringComparison.Ordinal);
}
