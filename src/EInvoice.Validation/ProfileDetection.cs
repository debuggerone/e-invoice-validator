// Detects invoice syntax and declared profile identifiers.

using System.Text;
using System.Xml;

namespace EInvoice.Validation;

public enum InvoiceSyntax
{
    UblInvoice, UblCreditNote, CrossIndustryInvoice, CrossDomainAcknowledgementAndResponse, EdifactInvoic
}
public sealed record ProfileIdentity(InvoiceSyntax Syntax, string SpecificationId, string? ProcessId);
public sealed record ProfileDetectionResult(ProfileIdentity? Identity, Issue? Error);

/// <summary>Extracts declared identifiers; does not assert compliance or select a fallback profile.</summary>
public static class ProfileDetection
{
    private const string Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private const string Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private const string CdarRsm = "urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100";
    private const string Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    public static ProfileDetectionResult Detect(byte[] xml) => Detect(xml, new XmlInputLimits());

    /// <summary>Detects the profile while enforcing the specified XML resource limits.</summary>
    public static ProfileDetectionResult Detect(byte[] xml, XmlInputLimits inputLimits)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(inputLimits);
        inputLimits.Validate();
        static ProfileDetectionResult Fail(string message) => new(null, new Issue("profile", "error", message));
        static ProfileDetectionResult XmlFail(string message) => new(null, new Issue("xml", "error", message));
        if (xml.Length > inputLimits.MaxBytes)
            return XmlFail("XML input exceeds byte limit");
        try
        {
            using var stream = new MemoryStream(xml, false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = inputLimits.MaxCharacters });
            InvoiceSyntax? syntax = null;
            string? contextNamespace = null;
            bool sawRoot = false, inContext = false, inGuideline = false, inProcess = false, mixed = false;
            int contexts = 0, guidelines = 0, processes = 0, specs = 0, processIds = 0, captureDepth = -1, nodes = 0;
            var specification = new StringBuilder();
            var process = new StringBuilder();
            StringBuilder? capture = null;
            while (reader.Read())
            {
                if (reader.Depth > inputLimits.MaxDepth)
                    return XmlFail("XML nesting exceeds depth limit");
                nodes += 1 + reader.AttributeCount;
                if (nodes > inputLimits.MaxNodes)
                    return XmlFail("XML node count exceeds limit");
                if (reader.NodeType == XmlNodeType.Element)
                {
                    if (capture is not null && reader.Depth > captureDepth)
                        mixed = true;
                    if (reader.Depth == 0)
                    {
                        sawRoot = true;
                        if (reader.LocalName == "Invoice" && reader.NamespaceURI == "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2")
                            syntax = InvoiceSyntax.UblInvoice;
                        else if (reader.LocalName == "CreditNote" && reader.NamespaceURI == "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2")
                            syntax = InvoiceSyntax.UblCreditNote;
                        else if (reader.LocalName == "CrossIndustryInvoice" && reader.NamespaceURI == Rsm)
                        {
                            syntax = InvoiceSyntax.CrossIndustryInvoice;
                            contextNamespace = Rsm;
                        }
                        else if (reader.LocalName == "CrossDomainAcknowledgementAndResponse" && reader.NamespaceURI == CdarRsm)
                        {
                            syntax = InvoiceSyntax.CrossDomainAcknowledgementAndResponse;
                            contextNamespace = CdarRsm;
                        }
                    }
                    else if ((syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && reader.Depth == 1 && reader.NamespaceURI == Cbc)
                    {
                        if (reader.LocalName == "CustomizationID")
                        {
                            specs++;
                            if (specs == 1)
                            {
                                capture = specification;
                                captureDepth = reader.Depth;
                            }
                        }
                        else if (reader.LocalName == "ProfileID")
                        {
                            processIds++;
                            if (processIds == 1)
                            {
                                capture = process;
                                captureDepth = reader.Depth;
                            }
                        }
                    }
                    else if (syntax is InvoiceSyntax.CrossIndustryInvoice or InvoiceSyntax.CrossDomainAcknowledgementAndResponse)
                    {
                        if (reader.Depth == 1 && reader.NamespaceURI == contextNamespace && reader.LocalName == "ExchangedDocumentContext")
                        {
                            contexts++;
                            inContext = !reader.IsEmptyElement;
                        }
                        else if (inContext && reader.Depth == 2 && reader.NamespaceURI == Ram && reader.LocalName == "GuidelineSpecifiedDocumentContextParameter")
                        {
                            guidelines++;
                            inGuideline = !reader.IsEmptyElement;
                        }
                        else if (inContext && reader.Depth == 2 && reader.NamespaceURI == Ram && reader.LocalName == "BusinessProcessSpecifiedDocumentContextParameter")
                        {
                            processes++;
                            inProcess = !reader.IsEmptyElement;
                        }
                        else if (reader.Depth == 3 && reader.NamespaceURI == Ram && reader.LocalName == "ID")
                        {
                            if (inGuideline)
                            {
                                specs++;
                                if (specs == 1)
                                {
                                    capture = specification;
                                    captureDepth = reader.Depth;
                                }
                            }
                            else if (inProcess)
                            {
                                processIds++;
                                if (processIds == 1)
                                {
                                    capture = process;
                                    captureDepth = reader.Depth;
                                }
                            }
                        }
                    }
                    if (reader.IsEmptyElement && capture is not null && reader.Depth == captureDepth)
                    {
                        capture = null;
                        captureDepth = -1;
                    }
                }
                else if (capture is not null && reader.NodeType is (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace))
                    capture.Append(reader.Value);
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (capture is not null && reader.Depth == captureDepth)
                    {
                        capture = null;
                        captureDepth = -1;
                    }
                    if (syntax is (InvoiceSyntax.CrossIndustryInvoice or InvoiceSyntax.CrossDomainAcknowledgementAndResponse) && reader.Depth == 2)
                    {
                        inGuideline = false;
                        inProcess = false;
                    }
                    if (syntax is (InvoiceSyntax.CrossIndustryInvoice or InvoiceSyntax.CrossDomainAcknowledgementAndResponse) && reader.Depth == 1)
                        inContext = false;
                }
            }
            if (!sawRoot)
                return Fail("Missing document root");
            if (syntax is null)
                return Fail("Unsupported document root");
            if (syntax is InvoiceSyntax.CrossIndustryInvoice or InvoiceSyntax.CrossDomainAcknowledgementAndResponse)
            {
                if (contexts != 1)
                    return Fail("Expected exactly one document context");
                if (guidelines != 1 || processes > 1)
                    return Fail("Missing or ambiguous context parameter");
                if (processes == 1 && processIds != 1)
                    return Fail("Missing or ambiguous business process ID");
            }
            if (specs != 1 || processIds > 1)
                return Fail("Missing or ambiguous profile identifiers");
            if (mixed)
                return Fail("Profile identifiers must be simple text");
            var spec = specification.ToString();
            var proc = processIds == 0 ? null : process.ToString();
            if (string.IsNullOrWhiteSpace(spec) || (proc is not null && string.IsNullOrWhiteSpace(proc)))
                return Fail("Empty profile identifier");
            return new(new(syntax.Value, spec, proc), null);
        }
        catch (XmlException e) { return new(null, new Issue("xml", "error", e.Message) { Line = e.LineNumber, Column = e.LinePosition }); }
    }
}
