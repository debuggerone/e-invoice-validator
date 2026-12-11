using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.SDK.Edifact;

/// <summary>Bridges XML invoice syntax and the restricted INVOIC exchange without silently dropping data.</summary>
public static class EdifactConversion
{
    public static EdifactWriteResult FromXml(byte[] xml, EdifactEnvelope envelope, bool allowLossy = false)
    {
        var source = InvoiceXml.Read(xml);
        if (!source.Succeeded) return new(null, source.UnsupportedPaths, source.Issues);
        var invoice = source.Document!;
        if ((invoice.Syntax == InvoiceSyntax.UblInvoice && invoice.TypeCode == "381") ||
            (invoice.Syntax == InvoiceSyntax.UblCreditNote && invoice.TypeCode == "380"))
            return new(null, source.UnsupportedPaths, [new Issue("conversion", "error", "The XML document type and invoice type code conflict.")]);
        var output = EdifactInvoic.Write(invoice, envelope, allowLossy: true);
        var losses = source.UnsupportedPaths.Concat(output.Losses).Distinct(StringComparer.Ordinal).ToArray();
        if (output.Data is null) return new(null, losses, output.Issues) { MissingFields = output.MissingFields };
        if (losses.Length != 0 && !allowLossy)
            return new(null, losses, [new Issue("conversion", "error", "Conversion would discard or change invoice data.")]) { MissingFields = output.MissingFields };
        return new(output.Data, losses, Array.Empty<Issue>()) { MissingFields = output.MissingFields };
    }

    public static InvoiceConversionResult ToXml(byte[] data, InvoiceSyntax target, bool allowLossy = false)
    {
        var source = EdifactInvoic.Read(data);
        if (!source.Succeeded) return new(null, source.Losses, source.Issues);
        var sourceLosses = source.Losses.Concat(source.MissingFields.Select(path => "/source" + path + " (not provided in INVOIC)")).ToArray();
        if (target is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote or InvoiceSyntax.CrossIndustryInvoice))
            return new(null, sourceLosses, [new Issue("conversion", "error", "Unsupported XML invoice target.")]);
        var envelopeLosses = new List<string> { "/UNB (interchange envelope is not represented in XML)", "/UNH/0062 (message reference is not represented in XML)" };
        if (source.Envelope is { Directory: EdifactDirectory.D01B })
            envelopeLosses.Add("/UNH/S009 (D01B EAN010 message identity is not represented in XML)");
        var document = source.Document!;
        if ((target == InvoiceSyntax.UblInvoice && document.TypeCode != "380") || (target == InvoiceSyntax.UblCreditNote && document.TypeCode != "381"))
            return new(null, sourceLosses, [new Issue("conversion", "error", "The target type does not match the INVOIC document type.")]);
        try
        {
            var targetModel = document with { Syntax = target };
            var xml = InvoiceXml.Write(targetModel);
            var replay = InvoiceXml.Read(xml);
            if (!replay.Succeeded) return new(null, sourceLosses, replay.Issues);
            var losses = sourceLosses.Concat(envelopeLosses).Concat(InvoiceConverter.CompareModel(targetModel, replay.Document!))
                .Concat(replay.UnsupportedPaths.Select(x => "/target" + x)).Distinct(StringComparer.Ordinal).ToArray();
            if (losses.Length != 0 && !allowLossy)
                return new(null, losses, [new Issue("conversion", "error", "XML generation would discard or change invoice data.")]);
            return new(xml, losses, Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Xml.XmlException)
        {
            return new(null, sourceLosses, [new Issue("conversion", "error", "XML generation failed: " + ex.Message)]);
        }
    }
}
