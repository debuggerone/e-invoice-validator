using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

/// <summary>
/// A deliberately syntax-neutral subset of an invoice. Values that the model does not
/// represent are reported by <see cref="InvoiceXml.Read"/> and must not be silently
/// discarded by a conversion.
/// </summary>
public sealed record InvoiceDocument
{
    public InvoiceSyntax Syntax { get; init; }
    public string? CustomizationId { get; init; }
    public string? ProcessId { get; init; }
    public string? Id { get; init; }
    public DateOnly? IssueDate { get; init; }
    public DateOnly? DueDate { get; init; }
    public string? TypeCode { get; init; }
    public string? CurrencyCode { get; init; }
    public string? BuyerReference { get; init; }
    public string? Note { get; init; }
    public InvoiceParty? Seller { get; init; }
    public InvoiceParty? Buyer { get; init; }
    public IReadOnlyList<InvoiceLine> Lines { get; init; } = Array.Empty<InvoiceLine>();
    public IReadOnlyList<InvoiceTaxSubtotal> TaxSubtotals { get; init; } = Array.Empty<InvoiceTaxSubtotal>();
    public InvoiceTotals? Totals { get; init; }
}

public sealed record InvoiceParty(
    string? Name,
    string? EndpointId = null,
    string? EndpointScheme = null,
    string? VatId = null,
    string? CountryCode = null);

public sealed record InvoiceLine(
    string? Id,
    string? Description,
    decimal? Quantity,
    string? UnitCode,
    decimal? UnitPrice,
    decimal? NetAmount,
    string? TaxCategoryCode,
    decimal? TaxPercent,
    string? TaxSchemeCode = null);

public sealed record InvoiceTaxSubtotal(string? CategoryCode, decimal? Percent, decimal? TaxableAmount, decimal? TaxAmount, string? TaxSchemeCode = null);

public sealed record InvoiceTotals(
    decimal? LineExtensionAmount,
    decimal? TaxExclusiveAmount,
    decimal? TaxAmount,
    decimal? TaxInclusiveAmount,
    decimal? AllowanceTotalAmount,
    decimal? ChargeTotalAmount,
    decimal? PrepaidAmount,
    decimal? PayableRoundingAmount,
    decimal? PayableAmount);

public sealed record InvoiceReadResult(
    InvoiceDocument? Document,
    IReadOnlyList<string> UnsupportedPaths,
    IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Document is not null && Issues.Count == 0;
}

/// <summary>Reads and writes the invoice fields currently represented by the public SDK model.</summary>
public static class InvoiceXml
{
    private const int MaxBytes = 40_000_000;
    private const long MaxCharacters = 20_000_000;
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XNamespace InvoiceNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    private static readonly XNamespace CreditNoteNs = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Udt = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100";

    public static InvoiceReadResult Read(byte[] xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.Length > MaxBytes)
            return Failure("Invoice XML exceeds the byte limit.");

        try
        {
            using var stream = new MemoryStream(xml, writable: false);
            {
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MaxCharacters,
                    MaxCharactersFromEntities = 0,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true
                });
                while (reader.Read())
                {
                    if (reader.Depth > 128)
                        return Failure("Invoice XML nesting exceeds the depth limit.");
                }
            }
            stream.Position = 0;
            using var safeReader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxCharacters,
                MaxCharactersFromEntities = 0
            });
            var root = XDocument.Load(safeReader, LoadOptions.None).Root;
            if (root is null) return Failure("Invoice XML has no document element.");
            if (root.Name == InvoiceNs + "Invoice") return ReadUbl(root, InvoiceSyntax.UblInvoice);
            if (root.Name == CreditNoteNs + "CreditNote") return ReadUbl(root, InvoiceSyntax.UblCreditNote);
            if (root.Name == Rsm + "CrossIndustryInvoice") return ReadCii(root);
            return Failure("Unsupported invoice syntax or root element.");
        }
        catch (XmlException ex)
        {
            return Failure("Malformed or unsafe invoice XML: " + ex.Message);
        }
        catch (FormatException ex)
        {
            return Failure("Invalid invoice value: " + ex.Message);
        }
        catch (OverflowException ex)
        {
            return Failure("Invoice value exceeds the supported numeric range: " + ex.Message);
        }
    }

    public static byte[] Write(InvoiceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var root = document.Syntax switch
        {
            InvoiceSyntax.UblInvoice => WriteUbl(document, InvoiceNs, "Invoice"),
            InvoiceSyntax.UblCreditNote => WriteUbl(document, CreditNoteNs, "CreditNote"),
            InvoiceSyntax.CrossIndustryInvoice => WriteCii(document),
            _ => throw new ArgumentOutOfRangeException(nameof(document), "Unsupported invoice syntax.")
        };
        return System.Text.Encoding.UTF8.GetBytes(new XDocument(new XDeclaration("1.0", "utf-8", null), root)
            .ToString(SaveOptions.DisableFormatting));
    }

    private static InvoiceReadResult ReadUbl(XElement root, InvoiceSyntax syntax)
    {
        var unsupported = new List<string>();
        CollectUblLosses(root, syntax, unsupported, "/"+root.Name.LocalName, Text(root.Element(Cbc+"DocumentCurrencyCode")));

        var parties = ReadUblParties(root);
        var linesName = syntax == InvoiceSyntax.UblInvoice ? Cac+"InvoiceLine" : Cac+"CreditNoteLine";
        var lines = root.Elements(linesName).Select(ReadUblLine).ToArray();
        var taxTotal = root.Element(Cac+"TaxTotal");
        var tax = root.Elements(Cac+"TaxTotal").SelectMany(x => x.Elements(Cac+"TaxSubtotal")).Select(ReadUblTax).ToArray();
        var totals = root.Element(Cac+"LegalMonetaryTotal");
        var taxAmount = Amount(taxTotal?.Element(Cbc+"TaxAmount"));
        var doc = new InvoiceDocument
        {
            Syntax = syntax,
            CustomizationId = Text(root.Element(Cbc+"CustomizationID")),
            ProcessId = Text(root.Element(Cbc+"ProfileID")),
            Id = Text(root.Element(Cbc+"ID")),
            IssueDate = Date(root.Element(Cbc+"IssueDate")),
            DueDate = Date(root.Element(Cbc+"DueDate")),
            TypeCode = Text(root.Element(Cbc+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"))),
            CurrencyCode = Text(root.Element(Cbc+"DocumentCurrencyCode")),
            BuyerReference = Text(root.Element(Cbc+"BuyerReference")),
            Note = Text(root.Element(Cbc+"Note")),
            Seller = parties.Seller,
            Buyer = parties.Buyer,
            Lines = lines,
            TaxSubtotals = tax,
            Totals = totals is null ? null : new InvoiceTotals(
                Amount(totals.Element(Cbc+"LineExtensionAmount")), Amount(totals.Element(Cbc+"TaxExclusiveAmount")), taxAmount,
                Amount(totals.Element(Cbc+"TaxInclusiveAmount")), Amount(totals.Element(Cbc+"AllowanceTotalAmount")),
                Amount(totals.Element(Cbc+"ChargeTotalAmount")), Amount(totals.Element(Cbc+"PrepaidAmount")),
                Amount(totals.Element(Cbc+"PayableRoundingAmount")), Amount(totals.Element(Cbc+"PayableAmount")))
        };
        return new(doc, unsupported, Array.Empty<Issue>());
    }

    private static (InvoiceParty? Seller, InvoiceParty? Buyer) ReadUblParties(XElement root) =>
        (ReadUblParty(root.Element(Cac+"AccountingSupplierParty")?.Element(Cac+"Party")),
         ReadUblParty(root.Element(Cac+"AccountingCustomerParty")?.Element(Cac+"Party")));

    private static InvoiceParty? ReadUblParty(XElement? party)
    {
        if (party is null) return null;
        var address = party.Element(Cac+"PostalAddress");
        return new InvoiceParty(
            Text(party.Element(Cac+"PartyLegalEntity")?.Element(Cbc+"RegistrationName")) ?? Text(party.Element(Cac+"PartyName")?.Element(Cbc+"Name")),
            Text(party.Element(Cbc+"EndpointID")), (string?)party.Element(Cbc+"EndpointID")?.Attribute("schemeID"),
            Text(party.Element(Cac+"PartyTaxScheme")?.Element(Cbc+"CompanyID")),
            Text(address?.Element(Cac+"Country")?.Element(Cbc+"IdentificationCode")));
    }

    private static InvoiceLine ReadUblLine(XElement line)
    {
        var quantity = line.Element(Cbc+"InvoicedQuantity") ?? line.Element(Cbc+"CreditedQuantity");
        var tax = line.Element(Cac+"Item")?.Element(Cac+"ClassifiedTaxCategory");
        return new InvoiceLine(Text(line.Element(Cbc+"ID")), Text(line.Element(Cac+"Item")?.Element(Cbc+"Name")),
            Decimal(quantity), (string?)quantity?.Attribute("unitCode"), Amount(line.Element(Cac+"Price")?.Element(Cbc+"PriceAmount")),
            Amount(line.Element(Cbc+"LineExtensionAmount")), Text(tax?.Element(Cbc+"ID")), Decimal(tax?.Element(Cbc+"Percent")),
            Text(tax?.Element(Cac+"TaxScheme")?.Element(Cbc+"ID")));
    }

    private static InvoiceTaxSubtotal ReadUblTax(XElement subtotal)
    {
        var category = subtotal.Element(Cac+"TaxCategory");
        return new InvoiceTaxSubtotal(Text(category?.Element(Cbc+"ID")), Decimal(category?.Element(Cbc+"Percent")),
            Amount(subtotal.Element(Cbc+"TaxableAmount")), Amount(subtotal.Element(Cbc+"TaxAmount")),
            Text(category?.Element(Cac+"TaxScheme")?.Element(Cbc+"ID")));
    }

    private static void CollectUblLosses(XElement element, InvoiceSyntax syntax, List<string> losses, string path, string? documentCurrency)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == (syntax == InvoiceSyntax.UblInvoice ? InvoiceNs+"Invoice" : CreditNoteNs+"CreditNote") => new()
            {
                Cbc+"CustomizationID", Cbc+"ProfileID", Cbc+"ID", Cbc+"IssueDate", Cbc+"DueDate",
                Cbc+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), Cbc+"DocumentCurrencyCode",
                Cbc+"BuyerReference", Cbc+"Note", Cac+"AccountingSupplierParty", Cac+"AccountingCustomerParty",
                Cac+(syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine"), Cac+"TaxTotal", Cac+"LegalMonetaryTotal"
            },
            var n when n == Cac+"AccountingSupplierParty" || n == Cac+"AccountingCustomerParty" => new() { Cac+"Party" },
            var n when n == Cac+"Party" => new() { Cbc+"EndpointID", Cac+"PartyLegalEntity", Cac+"PartyName", Cac+"PartyTaxScheme", Cac+"PostalAddress" },
            var n when n == Cac+"PartyLegalEntity" => new() { Cbc+"RegistrationName" },
            var n when n == Cac+"PartyName" => new() { Cbc+"Name" },
            var n when n == Cac+"PartyTaxScheme" => new() { Cbc+"CompanyID" },
            var n when n == Cac+"PostalAddress" => new() { Cac+"Country" },
            var n when n == Cac+"Country" => new() { Cbc+"IdentificationCode" },
            var n when n == Cac+"InvoiceLine" || n == Cac+"CreditNoteLine" => new()
            {
                Cbc+"ID", Cbc+"InvoicedQuantity", Cbc+"CreditedQuantity", Cbc+"LineExtensionAmount", Cac+"Item", Cac+"Price"
            },
            var n when n == Cac+"Item" => new() { Cbc+"Name", Cac+"ClassifiedTaxCategory" },
            var n when n == Cac+"ClassifiedTaxCategory" => new() { Cbc+"ID", Cbc+"Percent" },
            var n when n == Cac+"TaxScheme" => new() { Cbc+"ID" },
            var n when n == Cac+"Price" => new() { Cbc+"PriceAmount" },
            var n when n == Cac+"TaxTotal" => new() { Cbc+"TaxAmount", Cac+"TaxSubtotal" },
            var n when n == Cac+"TaxSubtotal" => new() { Cbc+"TaxableAmount", Cbc+"TaxAmount", Cac+"TaxCategory" },
            var n when n == Cac+"TaxCategory" => new() { Cbc+"ID", Cbc+"Percent" },
            var n when n == Cac+"LegalMonetaryTotal" => new()
            {
                Cbc+"LineExtensionAmount", Cbc+"TaxExclusiveAmount", Cbc+"TaxInclusiveAmount", Cbc+"AllowanceTotalAmount",
                Cbc+"ChargeTotalAmount", Cbc+"PrepaidAmount", Cbc+"PayableRoundingAmount", Cbc+"PayableAmount"
            },
            _ => new()
        };
        foreach (var child in element.Elements())
        {
            var childPath = path+"/"+child.Name.LocalName;
            if (!supported.Contains(child.Name)) losses.Add(childPath);
            else CollectUblLosses(child, syntax, losses, childPath, documentCurrency);
        }
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.LocalName switch
            {
                "currencyID" => string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal),
                "schemeID" => element.Name == Cbc + "EndpointID",
                "unitCode" => element.Name == Cbc + "InvoicedQuantity" || element.Name == Cbc + "CreditedQuantity",
                _ => false
            };
            if (!modeled) losses.Add(path + "/@" + attribute.Name.LocalName);
        }
    }

    private static InvoiceReadResult ReadCii(XElement root)
    {
        var context = root.Element(Rsm+"ExchangedDocumentContext");
        var docNode = root.Element(Rsm+"ExchangedDocument");
        var transaction = root.Element(Rsm+"SupplyChainTradeTransaction");
        if (docNode is null || transaction is null) return Failure("CII document or transaction is missing.");
        var agreement = transaction.Element(Ram+"ApplicableHeaderTradeAgreement");
        var settlement = transaction.Element(Ram+"ApplicableHeaderTradeSettlement");
        var summation = settlement?.Element(Ram+"SpecifiedTradeSettlementHeaderMonetarySummation");
        var seller = agreement?.Element(Ram+"SellerTradeParty");
        var buyer = agreement?.Element(Ram+"BuyerTradeParty");
        var id = Text(docNode.Element(Ram+"ID"));
        var dateText = Text(docNode.Element(Ram+"IssueDateTime")?.Element(Udt+"DateTimeString"));
        DateOnly? date = null;
        if (dateText is not null && DateOnly.TryParseExact(dateText, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed)) date = parsed;
        var model = new InvoiceDocument
        {
            Syntax = InvoiceSyntax.CrossIndustryInvoice,
            CustomizationId = Text(context?.Element(Ram+"GuidelineSpecifiedDocumentContextParameter")?.Element(Ram+"ID")),
            ProcessId = Text(context?.Element(Ram+"BusinessProcessSpecifiedDocumentContextParameter")?.Element(Ram+"ID")),
            Id = id,
            IssueDate = date,
            DueDate = CiiDate(settlement?.Element(Ram+"SpecifiedTradePaymentTerms")?.Element(Ram+"DueDateDateTime")?.Element(Udt+"DateTimeString")),
            TypeCode = Text(docNode.Element(Ram+"TypeCode")),
            CurrencyCode = Text(settlement?.Element(Ram+"InvoiceCurrencyCode")),
            BuyerReference = Text(agreement?.Element(Ram+"BuyerReference")),
            Note = Text(docNode.Element(Ram+"IncludedNote")?.Element(Ram+"Content")),
            Seller = ReadCiiParty(seller),
            Buyer = ReadCiiParty(buyer),
            Lines = transaction.Elements(Ram+"IncludedSupplyChainTradeLineItem").Select(ReadCiiLine).ToArray(),
            TaxSubtotals = settlement?.Elements(Ram+"ApplicableTradeTax").Select(x => new InvoiceTaxSubtotal(
                Text(x.Element(Ram+"CategoryCode")), Decimal(x.Element(Ram+"RateApplicablePercent")),
                Decimal(x.Element(Ram+"BasisAmount")), Decimal(x.Element(Ram+"CalculatedAmount")), Text(x.Element(Ram+"TypeCode")))).ToArray() ?? Array.Empty<InvoiceTaxSubtotal>(),
            Totals = summation is null ? null : new InvoiceTotals(
                CiiAmount(summation, "LineTotalAmount"), CiiAmount(summation, "TaxBasisTotalAmount"), CiiAmount(summation, "TaxTotalAmount"),
                CiiAmount(summation, "GrandTotalAmount"), null, null, CiiAmount(summation, "TotalPrepaidAmount"), null,
                CiiAmount(summation, "DuePayableAmount"))
        };
        var unsupported = new List<string>();
        CollectCiiLosses(root, unsupported, "/CrossIndustryInvoice", model.CurrencyCode);
        return new(model, unsupported.Distinct(StringComparer.Ordinal).ToArray(), Array.Empty<Issue>());
    }

    private static void CollectCiiLosses(XElement element, List<string> losses, string path, string? documentCurrency)
    {
        HashSet<XName> supported = element.Name switch
        {
            var n when n == Rsm+"CrossIndustryInvoice" => new() { Rsm+"ExchangedDocumentContext", Rsm+"ExchangedDocument", Rsm+"SupplyChainTradeTransaction" },
            var n when n == Rsm+"ExchangedDocumentContext" => new() { Ram+"GuidelineSpecifiedDocumentContextParameter", Ram+"BusinessProcessSpecifiedDocumentContextParameter" },
            var n when n == Ram+"GuidelineSpecifiedDocumentContextParameter" || n == Ram+"BusinessProcessSpecifiedDocumentContextParameter" => new() { Ram+"ID" },
            var n when n == Rsm+"ExchangedDocument" => new() { Ram+"ID", Ram+"TypeCode", Ram+"IssueDateTime", Ram+"IncludedNote" },
            var n when n == Ram+"IssueDateTime" => new() { Udt+"DateTimeString" },
            var n when n == Ram+"IncludedNote" => new() { Ram+"Content" },
            var n when n == Rsm+"SupplyChainTradeTransaction" => new() { Ram+"ApplicableHeaderTradeAgreement", Ram+"ApplicableHeaderTradeDelivery", Ram+"IncludedSupplyChainTradeLineItem", Ram+"ApplicableHeaderTradeSettlement" },
            var n when n == Ram+"ApplicableHeaderTradeAgreement" => new() { Ram+"SellerTradeParty", Ram+"BuyerTradeParty", Ram+"BuyerReference" },
            var n when n == Ram+"SellerTradeParty" || n == Ram+"BuyerTradeParty" => new() { Ram+"Name", Ram+"URIUniversalCommunication", Ram+"SpecifiedTaxRegistration", Ram+"PostalTradeAddress" },
            var n when n == Ram+"URIUniversalCommunication" => new() { Ram+"URIID" },
            var n when n == Ram+"SpecifiedTaxRegistration" => new() { Ram+"ID" },
            var n when n == Ram+"PostalTradeAddress" => new() { Ram+"CountryID" },
            var n when n == Ram+"IncludedSupplyChainTradeLineItem" => new() { Ram+"AssociatedDocumentLineDocument", Ram+"SpecifiedTradeProduct", Ram+"SpecifiedLineTradeAgreement", Ram+"SpecifiedLineTradeDelivery", Ram+"SpecifiedLineTradeSettlement" },
            var n when n == Ram+"AssociatedDocumentLineDocument" => new() { Ram+"LineID" },
            var n when n == Ram+"SpecifiedTradeProduct" => new() { Ram+"Name" },
            var n when n == Ram+"SpecifiedLineTradeAgreement" => new() { Ram+"NetPriceProductTradePrice" },
            var n when n == Ram+"NetPriceProductTradePrice" => new() { Ram+"ChargeAmount" },
            var n when n == Ram+"SpecifiedLineTradeDelivery" => new() { Ram+"BilledQuantity" },
            var n when n == Ram+"SpecifiedLineTradeSettlement" => new() { Ram+"ApplicableTradeTax", Ram+"SpecifiedTradeSettlementLineMonetarySummation" },
            var n when n == Ram+"SpecifiedTradeSettlementLineMonetarySummation" => new() { Ram+"LineTotalAmount" },
            var n when n == Ram+"ApplicableHeaderTradeSettlement" => new() { Ram+"InvoiceCurrencyCode", Ram+"ApplicableTradeTax", Ram+"SpecifiedTradePaymentTerms", Ram+"SpecifiedTradeSettlementHeaderMonetarySummation" },
            var n when n == Ram+"ApplicableTradeTax" => new() { Ram+"TypeCode", Ram+"CategoryCode", Ram+"RateApplicablePercent", Ram+"BasisAmount", Ram+"CalculatedAmount" },
            var n when n == Ram+"SpecifiedTradePaymentTerms" => new() { Ram+"DueDateDateTime" },
            var n when n == Ram+"DueDateDateTime" => new() { Udt+"DateTimeString" },
            var n when n == Ram+"SpecifiedTradeSettlementHeaderMonetarySummation" => new() { Ram+"LineTotalAmount", Ram+"TaxBasisTotalAmount", Ram+"TaxTotalAmount", Ram+"GrandTotalAmount", Ram+"TotalPrepaidAmount", Ram+"DuePayableAmount" },
            _ => new()
        };
        if (element.Name == Ram + "ApplicableTradeTax" && path.Contains("/SpecifiedLineTradeSettlement/", StringComparison.Ordinal))
            supported = new() { Ram + "TypeCode", Ram + "CategoryCode", Ram + "RateApplicablePercent" };
        foreach (var child in element.Elements())
        {
            var childPath = path + "/" + child.Name.LocalName;
            if (!supported.Contains(child.Name)) losses.Add(childPath);
            else CollectCiiLosses(child, losses, childPath, documentCurrency);
        }
        foreach (var attribute in element.Attributes().Where(x => !x.IsNamespaceDeclaration))
        {
            var modeled = attribute.Name.LocalName switch
            {
                "currencyID" => string.Equals(attribute.Value, documentCurrency, StringComparison.Ordinal),
                "unitCode" => element.Name == Ram + "BilledQuantity",
                "schemeID" => element.Name == Ram + "URIID",
                "format" => element.Name == Udt + "DateTimeString" && attribute.Value == "102",
                _ => false
            };
            if (!modeled) losses.Add(path + "/@" + attribute.Name.LocalName);
        }
    }

    private static InvoiceLine ReadCiiLine(XElement line)
    {
        var documentLine = line.Element(Ram+"AssociatedDocumentLineDocument");
        var product = line.Element(Ram+"SpecifiedTradeProduct");
        var agreement = line.Element(Ram+"SpecifiedLineTradeAgreement");
        var price = agreement?.Element(Ram+"NetPriceProductTradePrice")?.Element(Ram+"ChargeAmount");
        var delivery = line.Element(Ram+"SpecifiedLineTradeDelivery")?.Element(Ram+"BilledQuantity");
        var settlement = line.Element(Ram+"SpecifiedLineTradeSettlement");
        var amount = settlement?.Element(Ram+"SpecifiedTradeSettlementLineMonetarySummation")?.Element(Ram+"LineTotalAmount");
        var tax = settlement?.Element(Ram+"ApplicableTradeTax");
        return new InvoiceLine(Text(documentLine?.Element(Ram+"LineID")), Text(product?.Element(Ram+"Name")),
            Decimal(delivery), (string?)delivery?.Attribute("unitCode"), Decimal(price), Decimal(amount),
            Text(tax?.Element(Ram+"CategoryCode")), Decimal(tax?.Element(Ram+"RateApplicablePercent")), Text(tax?.Element(Ram+"TypeCode")));
    }

    private static XElement WriteUbl(InvoiceDocument d, XNamespace rootNs, string rootName)
    {
        var root = new XElement(rootNs+rootName,
            new XAttribute(XNamespace.Xmlns+"cbc", Cbc), new XAttribute(XNamespace.Xmlns+"cac", Cac));
        Add(root, Cbc+"CustomizationID", d.CustomizationId);
        Add(root, Cbc+"ProfileID", d.ProcessId);
        Add(root, Cbc+"ID", d.Id);
        Add(root, Cbc+"IssueDate", d.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add(root, Cbc+"DueDate", d.DueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Add(root, Cbc+(d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceTypeCode" : "CreditNoteTypeCode"), d.TypeCode);
        Add(root, Cbc+"Note", d.Note);
        Add(root, Cbc+"DocumentCurrencyCode", d.CurrencyCode);
        Add(root, Cbc+"BuyerReference", d.BuyerReference);
        AddParty(root, "AccountingSupplierParty", d.Seller);
        AddParty(root, "AccountingCustomerParty", d.Buyer);
        var lineElements = new List<XElement>();
        foreach (var line in d.Lines)
        {
            var lineName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoiceLine" : "CreditNoteLine";
            var quantityName = d.Syntax == InvoiceSyntax.UblInvoice ? "InvoicedQuantity" : "CreditedQuantity";
            var element = new XElement(Cac+lineName);
            Add(element, Cbc+"ID", line.Id);
            if (line.Quantity is not null) element.Add(new XElement(Cbc+quantityName, new XAttribute("unitCode", line.UnitCode ?? "C62"), Format(line.Quantity)));
            AddAmount(element, "LineExtensionAmount", line.NetAmount, d.CurrencyCode);
            var item = new XElement(Cac+"Item");
            Add(item, Cbc+"Name", line.Description);
            if (line.TaxCategoryCode is not null)
            {
                var category = new XElement(Cac+"ClassifiedTaxCategory");
                Add(category, Cbc+"ID", line.TaxCategoryCode);
                Add(category, Cbc+"Percent", Format(line.TaxPercent));
                if (line.TaxSchemeCode is not null) category.Add(new XElement(Cac+"TaxScheme", new XElement(Cbc+"ID", line.TaxSchemeCode)));
                item.Add(category);
            }
            element.Add(item);
            var price = new XElement(Cac+"Price");
            AddAmount(price, "PriceAmount", line.UnitPrice, d.CurrencyCode);
            element.Add(price);
            lineElements.Add(element);
        }
        if (d.TaxSubtotals.Count > 0 || d.Totals?.TaxAmount is not null)
        {
            var total = new XElement(Cac+"TaxTotal");
            AddAmount(total, "TaxAmount", d.Totals?.TaxAmount ?? d.TaxSubtotals.Sum(x => x.TaxAmount ?? 0m), d.CurrencyCode);
            foreach (var t in d.TaxSubtotals)
            {
                var sub = new XElement(Cac+"TaxSubtotal");
                AddAmount(sub, "TaxableAmount", t.TaxableAmount, d.CurrencyCode);
                AddAmount(sub, "TaxAmount", t.TaxAmount, d.CurrencyCode);
                var category = new XElement(Cac+"TaxCategory");
                Add(category, Cbc+"ID", t.CategoryCode);
                Add(category, Cbc+"Percent", Format(t.Percent));
                if (t.TaxSchemeCode is not null) category.Add(new XElement(Cac+"TaxScheme", new XElement(Cbc+"ID", t.TaxSchemeCode)));
                sub.Add(category);
                total.Add(sub);
            }
            root.Add(total);
        }
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var total = new XElement(Cac+"LegalMonetaryTotal");
            AddAmount(total, "LineExtensionAmount", t.LineExtensionAmount, d.CurrencyCode);
            AddAmount(total, "TaxExclusiveAmount", t.TaxExclusiveAmount, d.CurrencyCode);
            AddAmount(total, "TaxInclusiveAmount", t.TaxInclusiveAmount, d.CurrencyCode);
            AddAmount(total, "AllowanceTotalAmount", t.AllowanceTotalAmount, d.CurrencyCode);
            AddAmount(total, "ChargeTotalAmount", t.ChargeTotalAmount, d.CurrencyCode);
            AddAmount(total, "PrepaidAmount", t.PrepaidAmount, d.CurrencyCode);
            AddAmount(total, "PayableRoundingAmount", t.PayableRoundingAmount, d.CurrencyCode);
            AddAmount(total, "PayableAmount", t.PayableAmount, d.CurrencyCode);
            root.Add(total);
        }
        root.Add(lineElements);
        return root;
    }

    private static XElement WriteCii(InvoiceDocument d)
    {
        var root = new XElement(Rsm+"CrossIndustryInvoice", new XAttribute(XNamespace.Xmlns+"ram", Ram), new XAttribute(XNamespace.Xmlns+"udt", Udt));
        root.Add(new XElement(Rsm+"ExchangedDocumentContext",
            new XElement(Ram+"GuidelineSpecifiedDocumentContextParameter", new XElement(Ram+"ID", d.CustomizationId ?? "")),
            d.ProcessId is null ? null : new XElement(Ram+"BusinessProcessSpecifiedDocumentContextParameter", new XElement(Ram+"ID", d.ProcessId))));
        root.Add(new XElement(Rsm+"ExchangedDocument", new XElement(Ram+"ID", d.Id ?? ""),
            d.TypeCode is null ? null : new XElement(Ram+"TypeCode", d.TypeCode),
            d.Note is null ? null : new XElement(Ram+"IncludedNote", new XElement(Ram+"Content", d.Note)),
            d.IssueDate is null ? null : new XElement(Ram+"IssueDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), d.IssueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)))));
        var agreement = new XElement(Ram+"ApplicableHeaderTradeAgreement", CiiParty("SellerTradeParty", d.Seller), CiiParty("BuyerTradeParty", d.Buyer));
        Add(agreement, Ram+"BuyerReference", d.BuyerReference);
        var lines = d.Lines.Select(CiiLine).ToArray();
        var settlement = new XElement(Ram+"ApplicableHeaderTradeSettlement");
        Add(settlement, Ram+"InvoiceCurrencyCode", d.CurrencyCode);
        foreach (var t in d.TaxSubtotals)
        {
            var tax = new XElement(Ram+"ApplicableTradeTax");
            AddCiiAmount(tax, "CalculatedAmount", t.TaxAmount, d.CurrencyCode);
            Add(tax, Ram+"TypeCode", t.TaxSchemeCode);
            AddCiiAmount(tax, "BasisAmount", t.TaxableAmount, d.CurrencyCode);
            Add(tax, Ram+"CategoryCode", t.CategoryCode);
            Add(tax, Ram+"RateApplicablePercent", Format(t.Percent));
            settlement.Add(tax);
        }
        if (d.DueDate is not null) settlement.Add(new XElement(Ram+"SpecifiedTradePaymentTerms", new XElement(Ram+"DueDateDateTime", new XElement(Udt+"DateTimeString", new XAttribute("format", "102"), d.DueDate.Value.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)))));
        if (d.Totals is not null)
        {
            var t = d.Totals;
            var sums = new XElement(Ram+"SpecifiedTradeSettlementHeaderMonetarySummation");
            AddCiiAmount(sums, "LineTotalAmount", t.LineExtensionAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxBasisTotalAmount", t.TaxExclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TaxTotalAmount", t.TaxAmount, d.CurrencyCode);
            AddCiiAmount(sums, "GrandTotalAmount", t.TaxInclusiveAmount, d.CurrencyCode);
            AddCiiAmount(sums, "TotalPrepaidAmount", t.PrepaidAmount, d.CurrencyCode);
            AddCiiAmount(sums, "DuePayableAmount", t.PayableAmount, d.CurrencyCode);
            settlement.Add(sums);
        }
        root.Add(new XElement(Rsm+"SupplyChainTradeTransaction", agreement, new XElement(Ram+"ApplicableHeaderTradeDelivery"), lines, settlement));
        return root;
    }

    private static XElement CiiLine(InvoiceLine line)
    {
        var delivery = new XElement(Ram+"SpecifiedLineTradeDelivery");
        if (line.Quantity is not null) delivery.Add(new XElement(Ram+"BilledQuantity", new XAttribute("unitCode", line.UnitCode ?? "C62"), Format(line.Quantity)));
        var settlement = new XElement(Ram+"SpecifiedLineTradeSettlement");
        var sums = new XElement(Ram+"SpecifiedTradeSettlementLineMonetarySummation");
        AddCiiAmount(sums, "LineTotalAmount", line.NetAmount, null);
        settlement.Add(sums);
        if (line.TaxCategoryCode is not null)
        {
            var tax = new XElement(Ram+"ApplicableTradeTax");
            Add(tax, Ram+"TypeCode", line.TaxSchemeCode);
            Add(tax, Ram+"CategoryCode", line.TaxCategoryCode);
            Add(tax, Ram+"RateApplicablePercent", Format(line.TaxPercent));
            settlement.Add(tax);
        }
        var agreement = new XElement(Ram+"SpecifiedLineTradeAgreement", new XElement(Ram+"NetPriceProductTradePrice"));
        AddCiiAmount(agreement.Element(Ram+"NetPriceProductTradePrice")!, "ChargeAmount", line.UnitPrice, null);
        return new XElement(Ram+"IncludedSupplyChainTradeLineItem",
            new XElement(Ram+"AssociatedDocumentLineDocument", new XElement(Ram+"LineID", line.Id ?? "")),
            new XElement(Ram+"SpecifiedTradeProduct", line.Description is null ? null : new XElement(Ram+"Name", line.Description)),
            agreement, delivery, settlement);
    }

    private static InvoiceParty? ReadCiiParty(XElement? party)
    {
        if (party is null) return null;
        var uri = party.Element(Ram+"URIUniversalCommunication")?.Element(Ram+"URIID");
        return new InvoiceParty(Text(party.Element(Ram+"Name")), Text(uri), (string?)uri?.Attribute("schemeID"),
            Text(party.Element(Ram+"SpecifiedTaxRegistration")?.Element(Ram+"ID")),
            Text(party.Element(Ram+"PostalTradeAddress")?.Element(Ram+"CountryID")));
    }

    private static XElement? CiiParty(string name, InvoiceParty? party)
    {
        if (party is null) return null;
        var result = new XElement(Ram+name, party.Name is null ? null : new XElement(Ram+"Name", party.Name));
        if (party.EndpointId is not null)
        {
            var uri = new XElement(Ram+"URIID", party.EndpointId);
            if (party.EndpointScheme is not null) uri.SetAttributeValue("schemeID", party.EndpointScheme);
            result.Add(new XElement(Ram+"URIUniversalCommunication", uri));
        }
        if (party.VatId is not null)
            result.Add(new XElement(Ram+"SpecifiedTaxRegistration", new XElement(Ram+"ID", new XAttribute("schemeID", "VA"), party.VatId)));
        if (party.CountryCode is not null)
            result.Add(new XElement(Ram+"PostalTradeAddress", new XElement(Ram+"CountryID", party.CountryCode)));
        return result;
    }

    private static void AddParty(XElement root, string name, InvoiceParty? party)
    {
        if (party is null) return;
        var node = new XElement(Cac+name, new XElement(Cac+"Party"));
        var p = node.Element(Cac+"Party")!;
        if (party.EndpointId is not null)
        {
            var endpoint = new XElement(Cbc+"EndpointID", party.EndpointId);
            if (party.EndpointScheme is not null) endpoint.SetAttributeValue("schemeID", party.EndpointScheme);
            p.Add(endpoint);
        }
        if (party.Name is not null) p.Add(new XElement(Cac+"PartyLegalEntity", new XElement(Cbc+"RegistrationName", party.Name)));
        if (party.VatId is not null) p.Add(new XElement(Cac+"PartyTaxScheme", new XElement(Cbc+"CompanyID", party.VatId)));
        if (party.CountryCode is not null) p.Add(new XElement(Cac+"PostalAddress", new XElement(Cac+"Country", new XElement(Cbc+"IdentificationCode", party.CountryCode))));
        root.Add(node);
    }

    private static void Add(XElement parent, XName name, string? value) { if (value is not null) parent.Add(new XElement(name, value)); }
    private static void AddAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is null) return;
        var element = new XElement(Cbc+name, Format(value));
        if (currency is not null) element.SetAttributeValue("currencyID", currency);
        parent.Add(element);
    }
    private static void AddCiiAmount(XElement parent, string name, decimal? value, string? currency)
    {
        if (value is not null)
        {
            var element = new XElement(Ram+name, Format(value));
            if (currency is not null) element.SetAttributeValue("currencyID", currency);
            parent.Add(element);
        }
    }
    private static decimal? CiiAmount(XElement? parent, string name) => Decimal(parent?.Element(Ram+name));
    private static string? Text(XElement? element) => element is null ? null : element.HasElements ? throw new FormatException("Expected simple text content.") : element.Value.Trim();
    private static DateOnly? Date(XElement? element) => element is null ? null : DateOnly.ParseExact(Text(element)!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private static DateOnly? CiiDate(XElement? element) => element is null ? null : DateOnly.ParseExact(Text(element)!, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
    private static decimal? Decimal(XElement? element) => element is null ? null : decimal.Parse(Text(element)!,
        System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
        System.Globalization.CultureInfo.InvariantCulture);
    private static decimal? Amount(XElement? element) => Decimal(element);
    private static string? Format(decimal? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static InvoiceReadResult Failure(string message) => new(null, Array.Empty<string>(), [new Issue("document", "error", message)]);
}

public sealed record InvoiceConversionResult(byte[]? Xml, IReadOnlyList<string> Losses, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Xml is not null && Issues.Count == 0;
}

/// <summary>Converts only modeled fields and refuses silent data loss by default.</summary>
public static class InvoiceConverter
{
    public static InvoiceConversionResult Convert(byte[] sourceXml, InvoiceSyntax targetSyntax, bool allowLossy = false)
    {
        var parsed = InvoiceXml.Read(sourceXml);
        if (parsed.Document is null) return new(null, parsed.UnsupportedPaths, parsed.Issues);
        var losses = parsed.UnsupportedPaths.ToList();
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.TypeCode is not (null or "380" or "381"))
            losses.Add("/CrossIndustryInvoice/ExchangedDocument/TypeCode (invoice type code mapping is not defined)");
        if ((targetSyntax == InvoiceSyntax.UblInvoice && parsed.Document.TypeCode == "381") ||
            (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.TypeCode == "380"))
            losses.Add("/ExchangedDocument/TypeCode (invoice versus credit-note type cannot be changed without loss)");
        losses = losses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (losses.Count > 0 && !allowLossy)
            return new(null, losses, [new Issue("conversion", "error", "Conversion would discard or reinterpret unsupported invoice data.")]);
        var typeCode = parsed.Document.TypeCode;
        if (targetSyntax == InvoiceSyntax.UblInvoice && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "380" or null) typeCode = "380";
        if (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "381" or null) typeCode = "381";
        try { return new(InvoiceXml.Write(parsed.Document with { Syntax = targetSyntax, TypeCode = typeCode }), losses, Array.Empty<Issue>()); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or XmlException)
        {
            return new(null, losses, [new Issue("conversion", "error", "Target serialization failed: " + ex.Message)]);
        }
    }
}
