using System.Globalization;
using System.Text;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;
using indice.Edi;

namespace EInvoice.SDK.Edifact;

/// <summary>Exchange identifiers are supplied by the trading partners, not inferred from invoice parties.</summary>
public enum EdifactDirectory { Unspecified, D96A, D22A, D01B }

public sealed record EdifactEnvelope(string Sender, string Recipient, DateTime PreparationTime,
    string InterchangeReference, string MessageReference, EdifactDirectory Directory = EdifactDirectory.Unspecified)
{
    /// <summary>UNH association code for D01B messages. It is not inferred from a partner or document.</summary>
    public string? AssociationCode { get; init; }
    /// <summary>Optional UNB sender identification qualifier for D01B messages.</summary>
    public string? SenderQualifier { get; init; }
    /// <summary>Optional UNB recipient identification qualifier for D01B messages.</summary>
    public string? RecipientQualifier { get; init; }
    public string? SenderRoutingAddress { get; init; }
    public string? RecipientRoutingAddress { get; init; }
    public string? ApplicationReference { get; init; }
    public string? ProcessingPriority { get; init; }
    public string? AcknowledgementRequest { get; init; }
    public string? CommunicationsAgreement { get; init; }
    public string? TestIndicator { get; init; }
    public string? CommonAccessReference { get; init; }
    public string? TransferSequence { get; init; }
    public string? TransferIndicator { get; init; }
}

public sealed record EdifactReadResult(InvoiceDocument? Document, EdifactEnvelope? Envelope,
    IReadOnlyList<string> Losses, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Document is not null && Issues.Count == 0;
    /// <summary>Fields absent from the source and potentially needed by a downstream invoice format; not a GS1 conformance verdict.</summary>
    public IReadOnlyList<string> MissingFields { get; init; } = Array.Empty<string>();
}

public sealed record EdifactWriteResult(byte[]? Data, IReadOnlyList<string> Losses, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Data is not null && Issues.Count == 0;
    /// <summary>Fields absent in generated D01B data and potentially needed by a downstream invoice format.</summary>
    public IReadOnlyList<string> MissingFields { get; init; } = Array.Empty<string>();
}

/// <summary>Result of the bounded EAN010 subset checks; complete directory and GS1 validation is not available.</summary>
public sealed record EdifactEancomValidation(bool SubsetMatches, bool Complete, IReadOnlyList<string> Losses, IReadOnlyList<Issue> Issues)
{
    public IReadOnlyList<string> MissingFields { get; init; } = Array.Empty<string>();
}

/// <summary>Restricted UNOC syntax 3 INVOIC subsets for D96A, D22A and D01B EAN010; see docs/edifact-invoic.md.</summary>
public static class EdifactInvoic
{
    private const int MaxBytes = 2_000_000;
    private const int MaxSegments = 20_000;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly Encoding Latin1 = Encoding.Latin1;

    /// <summary>Checks the implemented D01B EAN010 invoice subset without claiming full profile validation.</summary>
    public static EdifactEancomValidation ValidateEancom(byte[] data)
    {
        var parsed = Read(data);
        if (!parsed.Succeeded) return new(false, false, parsed.Losses, parsed.Issues);
        if (parsed.Envelope is not { Directory: EdifactDirectory.D01B, AssociationCode: "EAN010" })
            return new(false, false, parsed.Losses, [new Issue("edifact-profile", "error", "D01B INVOIC with EAN010 association is required.")]);
        return new(true, false, parsed.Losses, [new Issue("edifact-profile", "warning", "Complete D01B directory, GS1 EANCOM and partner rules have not been verified.")]) { MissingFields = parsed.MissingFields };
    }

    public static EdifactReadResult Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var segments = Tokenize(data);
            var cursor = new Cursor(segments);
            var losses = new List<string>();
            var missingFields = new List<string>();
            var unb = cursor.Take("UNB");
            unb.Expect(1, 0, "UNOC"); unb.Expect(1, 1, "3");
            var shortDate = unb.Required(4, 0);
            var time = unb.Required(4, 1);
            if (shortDate.Length != 6 || time.Length != 4 || !int.TryParse(shortDate.AsSpan(0, 2), NumberStyles.None, Invariant, out var year))
                throw new FormatException("Invalid UNB preparation date or time.");
            var stamp = (year >= 50 ? "19" : "20") + shortDate + time;
            if (!DateTime.TryParseExact(stamp, "yyyyMMddHHmm", Invariant, DateTimeStyles.None, out var prepared))
                throw new FormatException("Invalid UNB preparation date or time.");
            var envelope = new EdifactEnvelope(unb.Required(2, 0), unb.Required(3, 0), prepared,
                unb.Required(5, 0), "");
            var unh = cursor.Take("UNH");
            unh.Expect(2, 0, "INVOIC"); unh.Expect(2, 1, "D"); unh.Expect(2, 3, "UN");
            var directory = unh.Required(2, 2) switch { "96A" => EdifactDirectory.D96A, "22A" => EdifactDirectory.D22A, "01B" => EdifactDirectory.D01B, _ => throw new FormatException("Unsupported INVOIC directory.") };
            if (directory == EdifactDirectory.D01B)
            {
                unb.Shape((1, 0), (1, 1), (2, 0), (2, 1), (2, 2), (3, 0), (3, 1), (3, 2), (4, 0), (4, 1), (5, 0), (7, 0), (8, 0), (9, 0), (10, 0), (11, 0));
                unh.Shape((1, 0), (2, 0), (2, 1), (2, 2), (2, 3), (2, 4), (3, 0), (4, 0), (4, 1));
                unh.Expect(2, 4, "EAN010");
                CheckInterchangeQualifier(unb.Required(2, 0), unb.Optional(2, 1));
                CheckInterchangeQualifier(unb.Required(3, 0), unb.Optional(3, 1));
            }
            else
            {
                unb.Shape((1, 0), (1, 1), (2, 0), (3, 0), (4, 0), (4, 1), (5, 0));
                unh.Shape((1, 0), (2, 0), (2, 1), (2, 2), (2, 3));
            }
            envelope = envelope with { MessageReference = unh.Required(1, 0), Directory = directory,
                AssociationCode = directory == EdifactDirectory.D01B ? "EAN010" : null,
                SenderQualifier = directory == EdifactDirectory.D01B ? unb.Optional(2, 1) : null,
                RecipientQualifier = directory == EdifactDirectory.D01B ? unb.Optional(3, 1) : null,
                SenderRoutingAddress = directory == EdifactDirectory.D01B ? unb.Optional(2, 2) : null,
                RecipientRoutingAddress = directory == EdifactDirectory.D01B ? unb.Optional(3, 2) : null,
                ApplicationReference = directory == EdifactDirectory.D01B ? unb.Optional(7, 0) : null,
                ProcessingPriority = directory == EdifactDirectory.D01B ? unb.Optional(8, 0) : null,
                AcknowledgementRequest = directory == EdifactDirectory.D01B ? unb.Optional(9, 0) : null,
                CommunicationsAgreement = directory == EdifactDirectory.D01B ? unb.Optional(10, 0) : null,
                TestIndicator = directory == EdifactDirectory.D01B ? unb.Optional(11, 0) : null,
                CommonAccessReference = directory == EdifactDirectory.D01B ? unh.Optional(3, 0) : null,
                TransferSequence = directory == EdifactDirectory.D01B ? unh.Optional(4, 0) : null,
                TransferIndicator = directory == EdifactDirectory.D01B ? unh.Optional(4, 1) : null };
            var messageStart = cursor.Position - 1;
            if (directory == EdifactDirectory.D01B)
            {
                CheckLength(envelope.MessageReference, 14, "Message reference");
                CheckLength(envelope.InterchangeReference, 14, "Interchange reference");
            }
            var bgm = cursor.Take("BGM");
            bgm.Shape((1, 0), (2, 0), (3, 0));
            var type = bgm.Required(1, 0);
            if (type is not ("380" or "381")) throw new FormatException("Only BGM document codes 380 and 381 are supported.");
            var id = bgm.Required(2, 0);
            CheckLength(id, directory != EdifactDirectory.D22A ? 35 : 70, "Document identifier");
            bgm.Expect(3, 0, "9");
            DateOnly? issueDate = directory == EdifactDirectory.D01B ? null : ReadDate(cursor.Take("DTM"), "137");
            DateOnly? dueDate = null, deliveryDate = null, periodStart = null, periodEnd = null;
            while (cursor.Is("DTM"))
            {
                var dtm = cursor.Take("DTM");
                switch (dtm.Get(1, 0))
                {
                    case "137" when issueDate is null: issueDate = ReadDate(dtm, "137"); break;
                    case "13" when dueDate is null: dueDate = ReadDate(dtm, "13"); break;
                    case "35" when deliveryDate is null: deliveryDate = ReadDate(dtm, "35"); break;
                    case "194" when periodStart is null: periodStart = ReadDate(dtm, "194"); break;
                    case "206" when periodEnd is null: periodEnd = ReadDate(dtm, "206"); break;
                    default: throw new FormatException("Unsupported or duplicate header DTM qualifier.");
                }
            }
            if (issueDate is null) throw new FormatException("Invoice issue date DTM+137 is required.");
            string? paymentMeans = null;
            if (cursor.Is("PAI"))
            {
                var pai = cursor.Take("PAI"); pai.Shape((1, 2));
                paymentMeans = pai.Required(1, 2); CheckLength(paymentMeans, 3, "Payment means code");
            }
            var notes = new List<(string Subject, string Text)>();
            string? paymentTerms = null;
            while (cursor.Is("FTX"))
            {
                var note = ReadNote(cursor.Take("FTX"), directory);
                if (note.Subject == "PMT")
                {
                    if (paymentTerms is not null) throw new FormatException("Duplicate payment information.");
                    paymentTerms = note.Text;
                }
                else notes.Add(note);
            }
            var references = new Dictionary<string, string>(StringComparer.Ordinal);
            var invoices = new List<InvoiceReference>();
            while (cursor.Is("RFF"))
            {
                var rff = cursor.Take("RFF"); rff.Shape((1, 0), (1, 1));
                var qualifier = rff.Required(1, 0); var reference = rff.Required(1, 1);
                CheckLength(reference, directory != EdifactDirectory.D22A ? 35 : 70, "Reference identifier");
                if (qualifier == "IV")
                {
                    DateOnly? referenceDate = cursor.Is("DTM") ? ReadDate(cursor.Take("DTM"), "171") : null;
                    invoices.Add(new InvoiceReference(reference, referenceDate));
                }
                else
                {
                    if (qualifier is not ("ON" or "VN" or "CT" or "AAK" or "AEP" or "ALO" or "PQ") || !references.TryAdd(qualifier, reference))
                        throw new FormatException("Unsupported or duplicate header reference.");
                    if (directory == EdifactDirectory.D01B && cursor.Is("DTM"))
                    {
                        _ = ReadDate(cursor.Take("DTM"), "171");
                        losses.Add("/RFF[" + qualifier + "]/DTM/171 (reference date is not represented in the invoice model)");
                    }
                }
            }
            InvoiceParty? seller = null, buyer = null;
            var bank = EmptyBank;
            for (var partyIndex = 0; partyIndex < 2; partyIndex++)
            {
                var partySegment = cursor.Take("NAD");
                var role = partySegment.Required(1, 0);
                if (directory != EdifactDirectory.D01B && role != (partyIndex == 0 ? "SU" : "BY")) throw new FormatException("Unexpected party order.");
                if (role == "SU" && seller is null)
                {
                    seller = ReadParty(partySegment, role, directory, requireName: directory != EdifactDirectory.D01B);
                    if (cursor.Is("FII")) bank = ReadBankAccount(cursor.Take("FII"), directory);
                    seller = ReadPartyDetails(cursor, seller, directory);
                }
                else if (role == "BY" && buyer is null)
                    buyer = ReadPartyDetails(cursor, ReadParty(partySegment, role, directory, requireName: directory != EdifactDirectory.D01B), directory);
                else throw new FormatException("Seller and buyer parties are required exactly once.");
            }
            if (seller is null || buyer is null) throw new FormatException("Seller and buyer parties are required.");
            if (directory == EdifactDirectory.D01B)
            {
                CheckEancomParty(seller); CheckEancomParty(buyer);
                if (string.IsNullOrWhiteSpace(seller.Name)) missingFields.Add("/Seller/Name");
                if (string.IsNullOrWhiteSpace(buyer.Name)) missingFields.Add("/Buyer/Name");
            }
            InvoicePayee? payee = null;
            if (cursor.IsParty("PE"))
            {
                payee = ReadPayee(cursor.Take("NAD"), directory);
                if (bank.Account is not null || bank.Name is not null || bank.AdditionalName is not null || bank.Currency is not null || bank.Bic is not null || bank.Details is not null)
                    throw new FormatException("A seller bank account cannot be attributed to a separate payee.");
                if (cursor.Is("FII")) bank = ReadBankAccount(cursor.Take("FII"), directory);
            }
            var delivery = cursor.IsParty("DP") ? ReadDelivery(cursor, directory) : null;
            string? currency = null;
            if (cursor.Is("CUX") || directory != EdifactDirectory.D01B)
            {
                var cux = cursor.Take("CUX"); cux.Shape((1, 0), (1, 1), (1, 2));
                cux.Expect(1, 0, "2"); cux.Expect(1, 2, "4"); currency = cux.Required(1, 1);
                if (directory == EdifactDirectory.D01B && (currency.Length != 3 || !currency.All(c => c is >= 'A' and <= 'Z'))) throw new FormatException("The supported invoice currency is a three-letter uppercase code.");
            }
            else missingFields.Add("/CurrencyCode");
            var adjustments = ReadAdjustments(cursor, 9999);
            var lines = new List<InvoiceLine>();
            while (cursor.Is("LIN"))
            {
                var lin = cursor.Take("LIN"); var lineId = lin.Required(1, 0); CheckLineId(lineId, directory);
                var identifierStart = cursor.Position - 1;
                var (sellerItem, buyerItem, standardItem) = ReadItemIdentifiers(cursor, lin, directory);
                if (directory == EdifactDirectory.D01B)
                {
                    if (lin.Optional(3, 0) is not null) losses.Add("/LIN/C212 (identifier location is not retained by the invoice model)");
                    foreach (var identifierSegment in segments.Segments.Skip(identifierStart).Take(cursor.Position - identifierStart))
                        for (var element = identifierSegment.Tag == "LIN" ? 3 : 2; element < identifierSegment.Values.Count; element++)
                            if (identifierSegment.Get(element, 1) == "EN") losses.Add("/" + identifierSegment.Tag + "/C212/7143 (EN qualifier is not retained by the invoice model)");
                }
                string? description = null, unit = null;
                decimal? quantity = null;
                if (cursor.Is("IMD") || directory != EdifactDirectory.D01B)
                {
                    var imd = cursor.Take("IMD"); imd.Shape((1, 0), (3, 3)); imd.Expect(1, 0, "F"); description = imd.Required(3, 3); CheckLength(description, directory != EdifactDirectory.D22A ? 35 : 256, "Item description");
                }
                if (cursor.Is("QTY") || directory != EdifactDirectory.D01B)
                {
                    var qty = cursor.Take("QTY"); qty.Shape((1, 0), (1, 1), (1, 2)); qty.Expect(1, 0, "47");
                    quantity = Number(qty.Required(1, 1), cursor.DecimalMark); unit = directory == EdifactDirectory.D01B ? qty.Optional(1, 2) : qty.Required(1, 2);
                }
                var origin = cursor.Is("ALI") ? ReadOrigin(cursor.Take("ALI")) : null;
                DateOnly? linePeriodStart = null, linePeriodEnd = null;
                while (cursor.Is("DTM"))
                {
                    var dtm = cursor.Take("DTM");
                    switch (dtm.Get(1, 0))
                    {
                        case "194" when linePeriodStart is null: linePeriodStart = ReadDate(dtm, "194"); break;
                        case "206" when linePeriodEnd is null: linePeriodEnd = ReadDate(dtm, "206"); break;
                        default: throw new FormatException("Unsupported or duplicate line DTM qualifier.");
                    }
                }
                string? lineNote = null;
                if (cursor.Is("FTX"))
                {
                    var note = ReadNote(cursor.Take("FTX"), directory);
                    if (note.Subject != "AAI") throw new FormatException("Only AAI line notes are supported.");
                    lineNote = note.Text;
                }
                decimal? amount = null, price = null, priceBase = null;
                string? priceBaseUnit = null;
                if (cursor.Is("MOA") || directory != EdifactDirectory.D01B) amount = ReadAmount(cursor.Take("MOA"), "203", cursor.DecimalMark);
                if (cursor.Is("PRI") || directory != EdifactDirectory.D01B)
                {
                    var pri = cursor.Take("PRI"); pri.Shape((1, 0), (1, 1), (1, 4), (1, 5)); pri.Expect(1, 0, "AAA");
                    price = Number(pri.Required(1, 1), cursor.DecimalMark);
                    var baseText = pri.Optional(1, 4); priceBase = baseText is null ? null : Number(baseText, cursor.DecimalMark);
                    priceBaseUnit = pri.Optional(1, 5);
                    if (priceBase is null && priceBaseUnit is not null) throw new FormatException("Price base unit requires a price base quantity.");
                    if (baseText is not null) CheckNumericDigits(baseText, 9, "Price base quantity");
                    CheckPriceBase(priceBase, priceBaseUnit, directory);
                }
                string? orderLine = null;
                if (cursor.Is("RFF"))
                {
                    var rff = cursor.Take("RFF"); rff.Shape((1, 0), (1, 1), (1, 2)); rff.Expect(1, 0, "ON");
                    var orderId = rff.Required(1, 1); CheckLength(orderId, directory != EdifactDirectory.D22A ? 35 : 70, "Purchase order reference");
                    var lineReference = directory == EdifactDirectory.D01B ? rff.Optional(1, 2) : rff.Required(1, 2);
                    CheckLength(lineReference, 6, "Purchase order line identifier");
                    if (lineReference is null || !references.TryGetValue("ON", out var headerOrder) || orderId != headerOrder)
                    {
                        if (directory != EdifactDirectory.D01B) throw new FormatException("Line purchase order reference must match the header purchase order reference.");
                        losses.Add("/Lines/" + lines.Count.ToString(Invariant) + "/RFF/ON (line order and line references cannot be represented independently of the header order)");
                    }
                    else orderLine = lineReference;
                    if (directory == EdifactDirectory.D01B && cursor.Is("DTM"))
                    {
                        _ = ReadDate(cursor.Take("DTM"), "171");
                        losses.Add("/Lines/" + lines.Count.ToString(Invariant) + "/RFF/ON/DTM/171 (reference date is not represented in the invoice model)");
                    }
                }
                string? taxType = null, category = null; decimal? rate = null;
                if (cursor.Is("TAX"))
                {
                    var tax = cursor.Take("TAX"); tax.Shape((1, 0), (2, 0), (5, 3), (6, 0)); tax.Expect(1, 0, "7");
                    taxType = tax.Required(2, 0); if (taxType != "VAT") throw new FormatException("Only VAT is supported in this bilateral subset."); rate = Number(tax.Required(5, 3), cursor.DecimalMark); category = tax.Required(6, 0);
                }
                var lineAdjustments = ReadAdjustments(cursor, directory != EdifactDirectory.D22A ? 15 : 30);
                if (directory == EdifactDirectory.D01B)
                {
                    var path = "/Lines/" + lines.Count.ToString(Invariant);
                    if (description is null) missingFields.Add(path + "/Description");
                    if (description is null && sellerItem is null && buyerItem is null && standardItem is null) missingFields.Add(path + "/ItemIdentification");
                    if (quantity is null) missingFields.Add(path + "/Quantity");
                    if (unit is null) missingFields.Add(path + "/UnitCode");
                    if (price is null) missingFields.Add(path + "/UnitPrice");
                    if (amount is null) missingFields.Add(path + "/NetAmount");
                }
                lines.Add(new InvoiceLine(lineId, description, quantity, unit, price, amount, category, rate, taxType, Adjustments: lineAdjustments, PriceBaseQuantity: priceBase, PriceBaseUnitCode: priceBaseUnit, SellerItemId: sellerItem, BuyerItemId: buyerItem, StandardItemId: standardItem, StandardItemScheme: standardItem is null ? null : "0160", PurchaseOrderLineId: orderLine, LineNote: lineNote, OriginCountryCode: origin, PeriodStart: linePeriodStart, PeriodEnd: linePeriodEnd));
            }
            if (lines.Count == 0) throw new FormatException("At least one invoice line is required.");
            var uns = cursor.Take("UNS"); uns.Shape((1, 0)); uns.Expect(1, 0, "S");
            var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
            while (cursor.Is("MOA"))
            {
                var moa = cursor.Take("MOA"); var code = moa.Get(1, 0);
                if ((code is not ("79" or "176" or "9" or "259" or "260") && !(directory == EdifactDirectory.D22A && code is ("389" or "388"))) || !amounts.TryAdd(code, ReadAmount(moa, code, cursor.DecimalMark)))
                    throw new FormatException("Unsupported or duplicate summary amount.");
            }
            if (!amounts.ContainsKey("9"))
            {
                if (directory != EdifactDirectory.D01B) throw new FormatException("Summary payable amount MOA+9 is required.");
                missingFields.Add("/Totals/PayableAmount");
            }
            var subtotals = new List<InvoiceTaxSubtotal>();
            while (cursor.Is("TAX"))
            {
                var tax = cursor.Take("TAX"); tax.Shape((1, 0), (2, 0), (5, 3), (6, 0)); tax.Expect(1, 0, "7");
                var scheme = tax.Required(2, 0); if (scheme != "VAT") throw new FormatException("Only VAT is supported in this bilateral subset."); var rate = Number(tax.Required(5, 3), cursor.DecimalMark); var category = tax.Required(6, 0);
                var taxable = ReadAmount(cursor.Take("MOA"), "125", cursor.DecimalMark);
                var taxAmount = ReadAmount(cursor.Take("MOA"), "124", cursor.DecimalMark);
                subtotals.Add(new InvoiceTaxSubtotal(category, rate, taxable, taxAmount, scheme));
            }
            var unt = cursor.Take("UNT"); unt.Shape((1, 0), (2, 0));
            if (!int.TryParse(unt.Required(1, 0), NumberStyles.None, Invariant, out var count) || count != cursor.Position - messageStart)
                throw new FormatException("UNT segment count does not match the message.");
            unt.Expect(2, 0, envelope.MessageReference);
            var unz = cursor.Take("UNZ"); unz.Shape((1, 0), (2, 0)); unz.Expect(1, 0, "1"); unz.Expect(2, 0, envelope.InterchangeReference);
            cursor.End();
            if (directory == EdifactDirectory.D01B)
            {
                var serviceIssues = new List<Issue>();
                foreach (var service in segments.Segments.Where(s => s.Tag is "UNB" or "UNH" or "UNS" or "UNT" or "UNZ"))
                    EdifactServiceSyntax.Validate(new EdifactSegment(service.Tag, service.Values.Skip(1).Select(e => (IReadOnlyList<string>)e.ToArray()).ToArray()), cursor.DecimalMark, serviceIssues);
                var error = serviceIssues.FirstOrDefault(x => x.Severity == "error");
                if (error is not null) throw new FormatException(error.Message);
            }
            decimal? A(string key) => amounts.TryGetValue(key, out var value) ? value : null;
            string? R(string key) => references.TryGetValue(key, out var value) ? value : null;
            var document = new InvoiceDocument
            {
                Syntax = InvoiceSyntax.EdifactInvoic, TypeCode = type, Id = id, IssueDate = issueDate,
                DueDate = dueDate, DeliveryDate = deliveryDate, PeriodStart = periodStart, PeriodEnd = periodEnd, CurrencyCode = currency, Seller = seller, Buyer = buyer, Payee = payee, Delivery = delivery,
                Note = notes.Count == 0 ? null : notes[0].Text, NoteSubjectCode = notes.Count == 0 ? null : notes[0].Subject,
                AdditionalNotes = notes.Skip(1).Select(n => n.Text).ToArray(), AdditionalNoteSubjectCodes = notes.Skip(1).Select(n => (string?)n.Subject).ToArray(),
                PurchaseOrderReference = R("ON"), SalesOrderReference = R("VN"), ContractReference = R("CT"),
                DespatchAdviceReference = R("AAK"), ReceivingAdviceReference = R("ALO"), ProjectReference = R("AEP"), PaymentReference = R("PQ"), PaymentTerms = paymentTerms,
                Payment = paymentMeans is null && bank.Account is null && bank.Bic is null ? null : new InvoicePayment(paymentMeans, bank.Account, bank.Bic),
                PaymentAccountName = bank.Name, PaymentAccountIsProprietary = bank.Account is not null, ReferencedInvoiceId = invoices.Count == 0 ? null : invoices[0].Id,
                ReferencedInvoiceDate = invoices.Count == 0 ? null : invoices[0].IssueDate, AdditionalInvoiceReferences = invoices.Skip(1).ToArray(),
                Lines = lines, Adjustments = adjustments, TaxSubtotals = subtotals,
                Totals = directory == EdifactDirectory.D01B && amounts.Count == 0 ? null : new InvoiceTotals(A("79"), A("389"), A("176"), A("388"), A("260"), A("259"), null, null, A("9"))
            };
            losses.AddRange(bank.Losses);
            if (bank.Account is not null) losses.Add("/FII/C078/3194 (account scheme is unspecified; represented as proprietary)");
            return new(document, envelope, losses, Array.Empty<Issue>()) { MissingFields = missingFields };
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return new(null, null, Array.Empty<string>(), [new Issue("edifact", "error", ex.Message)]);
        }
    }

    public static EdifactWriteResult Write(InvoiceDocument document, EdifactEnvelope envelope, bool allowLossy = false)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(envelope);
        try
        {
            if (envelope.Directory is not (EdifactDirectory.D96A or EdifactDirectory.D22A or EdifactDirectory.D01B)) throw new FormatException("Unsupported INVOIC directory.");
            if (envelope.Directory == EdifactDirectory.D01B)
            {
                if (envelope.AssociationCode != "EAN010") throw new FormatException("D01B INVOIC requires the EAN010 association code.");
                CheckInterchangeQualifier(envelope.Sender, envelope.SenderQualifier);
                CheckInterchangeQualifier(envelope.Recipient, envelope.RecipientQualifier);
            }
            else if (envelope.AssociationCode is not null || envelope.SenderQualifier is not null || envelope.RecipientQualifier is not null || EdifactRaw.HasExtendedEnvelope(envelope))
                throw new FormatException("This bilateral INVOIC profile does not support envelope qualifiers.");
            if (document.TypeCode is not ("380" or "381")) throw new FormatException("Document type code 380 or 381 is required.");
            if (document.IssueDate is null || document.Id is null || document.Seller is null || document.Buyer is null || document.Lines is null || document.Lines.Count == 0 ||
                (envelope.Directory != EdifactDirectory.D01B && (document.CurrencyCode is null || document.Totals?.PayableAmount is null)))
                throw new FormatException("Invoice ID, issue date, seller, buyer and lines are required; bilateral profiles also require currency and payable amount.");
            if (envelope.Directory == EdifactDirectory.D01B && document.CurrencyCode is { } invoiceCurrency && (invoiceCurrency.Length != 3 || !invoiceCurrency.All(c => c is >= 'A' and <= 'Z'))) throw new FormatException("The supported invoice currency is a three-letter uppercase code.");
            if (envelope.Directory == EdifactDirectory.D01B) { CheckEancomParty(document.Seller); CheckEancomParty(document.Buyer); }
            CheckLength(document.Id, envelope.Directory != EdifactDirectory.D22A ? 35 : 70, "Document identifier");
            ValidateComparisonInputs(document);
            if (document.TaxSubtotals is null || document.TaxSubtotals.Any(x => x is null)) throw new FormatException("Tax subtotals must not be null.");
            if (document.ReferencedInvoiceDate is not null && document.ReferencedInvoiceId is null) throw new FormatException("Referenced invoice date requires its reference.");
            if (document.AdditionalInvoiceReferences.Count != 0 && document.ReferencedInvoiceId is null) throw new FormatException("Additional invoice references require a first reference.");
            if (envelope.PreparationTime.Kind != DateTimeKind.Unspecified || envelope.PreparationTime.Year is < 1950 or > 2049 || envelope.PreparationTime.Second != 0 || envelope.PreparationTime.Ticks % TimeSpan.TicksPerSecond != 0)
                throw new FormatException("UNB preparation time must be timezone-free and a whole minute between 1950 and 2049.");
            if (envelope.Directory == EdifactDirectory.D01B) { CheckLength(Required(envelope.MessageReference), 14, "Message reference"); CheckLength(Required(envelope.InterchangeReference), 14, "Interchange reference"); }
            var s = new List<string>();
            var outputLength = 9;
            string E(string? value) => Escape(value);
            string N(decimal value) => value.ToString("0.############################", Invariant);
            void Add(string value)
            {
                if (s.Count >= MaxSegments) throw new FormatException("Too many segments.");
                outputLength += value.Length + 1;
                if (outputLength > MaxBytes) throw new FormatException("Interchange exceeds the byte limit.");
                s.Add(value);
            }
            void Date(string code, DateOnly date) => Add("DTM+" + code + ":" + date.ToString("yyyyMMdd", Invariant) + ":102");
            void Reference(string code, string? value) { if (value is not null) { CheckLength(value, envelope.Directory != EdifactDirectory.D22A ? 35 : 70, "Reference identifier"); Add("RFF+" + code + ":" + E(value)); } }
            string PartyAddress(string value, string? qualifier, string? route) => E(Required(value)) +
                (qualifier is not null || route is not null ? ":" + E(qualifier) : "") + (route is null ? "" : ":" + E(route));
            var unb = new List<string> { "UNB", "UNOC:3", PartyAddress(envelope.Sender, envelope.SenderQualifier, envelope.SenderRoutingAddress),
                PartyAddress(envelope.Recipient, envelope.RecipientQualifier, envelope.RecipientRoutingAddress), envelope.PreparationTime.ToString("yyMMdd:HHmm", Invariant), E(Required(envelope.InterchangeReference)),
                "", E(envelope.ApplicationReference), E(envelope.ProcessingPriority), E(envelope.AcknowledgementRequest), E(envelope.CommunicationsAgreement), E(envelope.TestIndicator) };
            while (unb[^1].Length == 0) unb.RemoveAt(unb.Count - 1);
            Add(string.Join("+", unb));
            var messageIdentity = envelope.Directory switch { EdifactDirectory.D96A => "96A:UN", EdifactDirectory.D22A => "22A:UN", _ => "01B:UN:EAN010" };
            if (envelope.TransferSequence is null && envelope.TransferIndicator is not null) throw new FormatException("A transfer indicator requires a sequence number.");
            var unh = "UNH+" + E(Required(envelope.MessageReference)) + "+INVOIC:D:" + messageIdentity;
            if (envelope.CommonAccessReference is not null || envelope.TransferSequence is not null) unh += "+" + E(envelope.CommonAccessReference);
            if (envelope.TransferSequence is not null) unh += "+" + E(envelope.TransferSequence) + (envelope.TransferIndicator is null ? "" : ":" + E(envelope.TransferIndicator));
            Add(unh);
            Add("BGM+" + document.TypeCode + "+" + E(Required(document.Id)) + "+9");
            Date("137", document.IssueDate.Value);
            if (document.DueDate is { } due) Date("13", due);
            if (document.DeliveryDate is { } delivery) Date("35", delivery);
            if (document.PeriodStart is { } periodStart) Date("194", periodStart);
            if (document.PeriodEnd is { } periodEnd) Date("206", periodEnd);
            if (document.Payment?.MeansCode is { } paymentMeans)
            {
                CheckLength(paymentMeans, 3, "Payment means code");
                Add("PAI+::" + E(Required(paymentMeans)));
            }
            void HeaderNote(string subject, string note) { if (subject != "PMT") Add(FormatNote(subject, note, envelope.Directory)); }
            if (document.Note is not null) HeaderNote(document.NoteSubjectCode ?? "AAI", document.Note);
            for (var i = 0; i < document.AdditionalNotes.Count; i++)
                HeaderNote(document.AdditionalNoteSubjectCodes.Count == 0 ? "AAI" : document.AdditionalNoteSubjectCodes[i] ?? "AAI", document.AdditionalNotes[i]);
            var paymentTerms = document.PaymentTerms;
            if (!string.IsNullOrWhiteSpace(paymentTerms) && paymentTerms.Length <= (envelope.Directory != EdifactDirectory.D22A ? 70 : 512)) Add(FormatNote("PMT", paymentTerms, envelope.Directory));
            Reference("ON", document.PurchaseOrderReference); Reference("VN", document.SalesOrderReference); Reference("CT", document.ContractReference); Reference("AAK", document.DespatchAdviceReference); Reference("ALO", document.ReceivingAdviceReference); Reference("AEP", document.ProjectReference); Reference("PQ", document.PaymentReference);
            Reference("IV", document.ReferencedInvoiceId);
            if (document.ReferencedInvoiceDate is { } referenced) Date("171", referenced);
            foreach (var reference in document.AdditionalInvoiceReferences)
            {
                Reference("IV", Required(reference.Id));
                if (reference.IssueDate is { } referenceDate) Date("171", referenceDate);
            }
            void Party(string code, InvoiceParty party) => Add(FormatParty(code, party, envelope.Directory, requireName: envelope.Directory != EdifactDirectory.D01B));
            if (envelope.Directory == EdifactDirectory.D01B) { Party("BY", document.Buyer); WritePartyDetails(document.Buyer, envelope.Directory, Add); }
            Party("SU", document.Seller);
            if (document.Payee is null && FormatBankAccount(document.Payment?.AccountId, document.PaymentAccountName, null, null, document.Payment?.FinancialInstitutionId, null, envelope.Directory) is { } bank) Add(bank);
            WritePartyDetails(document.Seller, envelope.Directory, Add);
            if (envelope.Directory != EdifactDirectory.D01B) { Party("BY", document.Buyer); WritePartyDetails(document.Buyer, envelope.Directory, Add); }
            if (document.Payee is { } payee && FormatPayee(payee, envelope.Directory) is { } payeeSegment)
            {
                Add(payeeSegment);
                if (FormatBankAccount(document.Payment?.AccountId, document.PaymentAccountName, null, null, document.Payment?.FinancialInstitutionId, null, envelope.Directory) is { } payeeBank) Add(payeeBank);
            }
            if (document.Delivery is { } deliveryInfo) WriteDelivery(deliveryInfo, envelope.Directory, Add);
            if (document.CurrencyCode is not null) Add("CUX+2:" + E(Required(document.CurrencyCode)) + ":4");
            WriteAdjustments(document.Adjustments, 9999, Add);
            foreach (var line in document.Lines)
            {
                if (line is null || line.Id is null || (envelope.Directory != EdifactDirectory.D01B && (line.Description is null || line.Quantity is null || line.UnitCode is null || line.UnitPrice is null || line.NetAmount is null)))
                    throw new FormatException("Each line requires ID, description, quantity, unit, price and net amount.");
                CheckLineId(line.Id, envelope.Directory);
                CheckLength(line.Description, envelope.Directory != EdifactDirectory.D22A ? 35 : 256, "Item description");
                Add("LIN+" + E(Required(line.Id)));
                foreach (var itemSegment in FormatItemIdentifiers(line.SellerItemId, line.BuyerItemId, line.StandardItemId, line.StandardItemScheme, envelope.Directory)) Add(itemSegment);
                if (line.Description is not null) Add("IMD+F++:::" + E(Required(line.Description)));
                if (line.Quantity is { } quantity) Add("QTY+47:" + N(quantity) + (line.UnitCode is null ? "" : ":" + E(Required(line.UnitCode))));
                if (line.OriginCountryCode is { } origin) { CheckLength(origin, 3, "Origin country"); Add("ALI+" + E(Required(origin))); }
                if (line.PeriodStart is { } linePeriodStart) Date("194", linePeriodStart);
                if (line.PeriodEnd is { } linePeriodEnd) Date("206", linePeriodEnd);
                if (line.LineNote is not null) Add(FormatNote("AAI", line.LineNote, envelope.Directory));
                if (line.NetAmount is { } netAmount) Add("MOA+203:" + N(netAmount));
                if (line.UnitPrice is { } unitPrice)
                {
                    if (line.PriceBaseQuantity is null && line.PriceBaseUnitCode is not null) throw new FormatException("Price base unit requires a price base quantity.");
                    CheckPriceBase(line.PriceBaseQuantity, line.PriceBaseUnitCode, envelope.Directory);
                    var priceSegment = "PRI+AAA:" + N(unitPrice);
                    if (line.PriceBaseQuantity is { } priceBase)
                    {
                        var baseText = N(priceBase); CheckNumericDigits(baseText, 9, "Price base quantity");
                        CheckLength(line.PriceBaseUnitCode, envelope.Directory != EdifactDirectory.D22A ? 3 : 8, "Price base unit");
                        priceSegment += ":::" + baseText + (line.PriceBaseUnitCode is null ? "" : ":" + E(line.PriceBaseUnitCode));
                    }
                    Add(priceSegment);
                }
                if (line.PurchaseOrderLineId is not null)
                {
                    CheckLength(line.PurchaseOrderLineId, 6, "Purchase order line identifier");
                    Add("RFF+ON:" + E(Required(document.PurchaseOrderReference)) + ":" + E(Required(line.PurchaseOrderLineId)));
                }
                if (line.TaxCategoryCode is not null && line.TaxPercent is not null && line.TaxSchemeCode is not null)
                {
                    if (line.TaxSchemeCode != "VAT") throw new FormatException("Only VAT is supported in this bilateral subset.");
                    Add("TAX+7+" + E(Required(line.TaxSchemeCode)) + "+++:::" + N(line.TaxPercent.Value) + "+" + E(Required(line.TaxCategoryCode)));
                }
                WriteAdjustments(line.Adjustments, envelope.Directory != EdifactDirectory.D22A ? 15 : 30, Add);
            }
            Add("UNS+S");
            void Amount(string code, decimal? value) { if (value is { } v) Add("MOA+" + code + ":" + N(v)); }
            Amount("79", document.Totals?.LineExtensionAmount);
            Amount("260", document.Totals?.AllowanceTotalAmount);
            Amount("259", document.Totals?.ChargeTotalAmount);
            if (envelope.Directory == EdifactDirectory.D22A) Amount("389", document.Totals?.TaxExclusiveAmount);
            Amount("176", document.Totals?.TaxAmount);
            if (envelope.Directory == EdifactDirectory.D22A) Amount("388", document.Totals?.TaxInclusiveAmount);
            Amount("9", document.Totals?.PayableAmount);
            foreach (var tax in document.TaxSubtotals)
            {
                if (tax.CategoryCode is null || tax.Percent is null || tax.TaxSchemeCode is null || tax.TaxableAmount is null || tax.TaxAmount is null)
                    throw new FormatException("Each tax subtotal requires scheme, category, rate, taxable amount and tax amount.");
                if (tax.TaxSchemeCode != "VAT") throw new FormatException("Only VAT is supported in this bilateral subset.");
                Add("TAX+7+" + E(Required(tax.TaxSchemeCode)) + "+++:::" + N(tax.Percent.Value) + "+" + E(Required(tax.CategoryCode)));
                Amount("125", tax.TaxableAmount); Amount("124", tax.TaxAmount);
            }
            Add("UNT+" + (s.Count).ToString(Invariant) + "+" + E(envelope.MessageReference));
            Add("UNZ+1+" + E(envelope.InterchangeReference));
            var text = "UNA:+.? '" + string.Join("'", s) + "'";
            if (text.Length > MaxBytes) throw new FormatException("Interchange exceeds the byte limit.");
            var data = WriteWithEdiNet(Tokenize(Latin1.GetBytes(text)).Segments);
            var replay = Read(data);
            if (!replay.Succeeded) throw new FormatException("Generated interchange could not be read: " + string.Join("; ", replay.Issues.Select(x => x.Message)));
            if (envelope.Directory == EdifactDirectory.D01B && replay.Envelope != envelope)
                throw new FormatException("Generated interchange changed envelope metadata.");
            var losses = InvoiceConverter.CompareModel(document, replay.Document!);
            losses.AddRange(replay.Losses);
            if (losses.Count > 0 && !allowLossy)
                return new(null, losses, [new Issue("edifact", "error", "Generation would discard or change modeled data.")]) { MissingFields = replay.MissingFields };
            return new(data, losses, Array.Empty<Issue>()) { MissingFields = replay.MissingFields };
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            return new(null, Array.Empty<string>(), [new Issue("edifact", "error", ex.Message)]);
        }
    }

    internal static string Required(string? value) => !string.IsNullOrWhiteSpace(value) ? value : throw new FormatException("A required EDIFACT value is empty.");
    internal static void CheckInterchangeQualifier(string value, string? qualifier)
    {
        CheckLength(Required(value), 35, "Interchange identifier");
        if (qualifier is not (null or "14")) throw new FormatException("Only unqualified or qualifier 14 interchange identifiers are supported.");
        if (qualifier == "14" && (value.Length != 13 || !IsGtin(value))) throw new FormatException("Qualifier 14 requires a valid 13-digit GLN check digit.");
    }

    internal static void CheckEancomParty(InvoiceParty party)
    {
        if (party.PartyGlobalId is not null && party.PartyGlobalScheme == "0088" && (party.PartyGlobalId.Length != 13 || !IsGtin(party.PartyGlobalId)))
            throw new FormatException("A GS1 party identifier must be a 13-digit GLN with a valid check digit.");
        if (string.IsNullOrWhiteSpace(party.Name) && string.IsNullOrWhiteSpace(party.PartyLocalId) &&
            (party.PartyGlobalScheme != "0088" || string.IsNullOrWhiteSpace(party.PartyGlobalId)))
            throw new FormatException("A seller or buyer requires a name or a supported identifier.");
    }
    internal static string Escape(string? value)
    {
        if (value is null) return "";
        if (value.Length > 4096) throw new FormatException("Segment component limit exceeded.");
        var result = new StringBuilder();
        foreach (var c in value)
        {
            if (c is < ' ' or > '\u00ff' || c is >= '\u007f' and < '\u00a0')
                throw new FormatException("Text is outside the supported UNOC repertoire.");
            if (c is ':' or '+' or '?' or '\'') result.Append('?');
            result.Append(c);
        }
        return result.ToString();
    }

    internal static decimal Number(string text, char mark)
    {
        if (text.Length == 0 || text.Length > 30) throw new FormatException("Invalid numeric value.");
        var offset = text[0] == '-' ? 1 : 0;
        var digits = 0; var points = 0;
        for (var i = offset; i < text.Length; i++)
        {
            if (text[i] is >= '0' and <= '9') digits++;
            else if (text[i] == mark && ++points == 1 && i > offset && i < text.Length - 1) { }
            else throw new FormatException("Invalid numeric value.");
        }
        if (digits == 0 || digits > 28 || !decimal.TryParse(text.Replace(mark, '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Invariant, out var value))
            throw new FormatException("Numeric value is outside the supported range.");
        return value;
    }

    internal static DateOnly ReadDate(Segment segment, string qualifier)
    {
        segment.Shape((1, 0), (1, 1), (1, 2)); segment.Expect(1, 0, qualifier); segment.Expect(1, 2, "102");
        if (!DateOnly.TryParseExact(segment.Required(1, 1), "yyyyMMdd", Invariant, DateTimeStyles.None, out var result))
            throw new FormatException("Invalid DTM date.");
        return result;
    }
    internal static decimal ReadAmount(Segment segment, string qualifier, char mark)
    {
        segment.Shape((1, 0), (1, 1)); segment.Expect(1, 0, qualifier);
        return Number(segment.Required(1, 1), mark);
    }
    internal static string ReadOrigin(Segment segment)
    {
        segment.Shape((1, 0)); var value = segment.Required(1, 0); CheckLength(value, 3, "Origin country"); return value;
    }
    internal sealed record BankAccountData(string? Account, string? Name, string? AdditionalName, string? Currency, string? Bic, EdifactInstitution? Details, IReadOnlyList<string> Losses);
    internal static BankAccountData EmptyBank { get; } = new(null, null, null, null, null, null, Array.Empty<string>());
    internal static BankAccountData ReadBankAccount(Segment segment, EdifactDirectory directory)
    {
        segment.Shape((1, 0), (2, 0), (2, 1), (2, 2), (2, 3), (3, 0), (3, 1), (3, 2), (3, 3), (3, 4), (3, 5), (3, 6), (3, 7), (4, 0)); segment.Expect(1, 0, "RB");
        var account = segment.Optional(2, 0); var name = segment.Optional(2, 1);
        var additionalName = segment.Optional(2, 2); var accountCurrency = segment.Optional(2, 3);
        var institution = segment.Optional(3, 0); var list = segment.Optional(3, 1); var agency = segment.Optional(3, 2);
        var branch = segment.Optional(3, 3); var branchList = segment.Optional(3, 4); var branchAgency = segment.Optional(3, 5);
        var institutionName = segment.Optional(3, 6); var location = segment.Optional(3, 7); var country = segment.Optional(4, 0);
        if (account is null && name is null && additionalName is null && accountCurrency is null && institution is null && branch is null && institutionName is null && location is null && country is null) throw new FormatException("FII requires account or institution details.");
        if (account is not null) { Required(account); CheckLength(account, 35, "Account identifier"); }
        if (name is not null) { Required(name); CheckLength(name, 35, "Account holder name"); }
        CheckLength(additionalName, 35, "Additional account holder name"); CheckLength(accountCurrency, 3, "Account currency");
        if (institution is null && (list is not null || agency is not null)) throw new FormatException("Institution qualifiers require an identifier.");
        if (branch is null && (branchList is not null || branchAgency is not null)) throw new FormatException("Branch qualifiers require an identifier.");
        if (institution is not null) { Required(institution); CheckLength(institution, 11, "Institution identifier"); }
        CheckLength(list, directory != EdifactDirectory.D22A ? 3 : 17, "Institution code list"); CheckLength(agency, 3, "Institution agency");
        CheckLength(branch, 17, "Branch identifier"); CheckLength(branchList, directory != EdifactDirectory.D22A ? 3 : 17, "Branch code list"); CheckLength(branchAgency, 3, "Branch agency");
        CheckLength(institutionName, 70, "Institution name"); CheckLength(location, 70, "Institution branch location"); CheckLength(country, 3, "Institution country");
        var losses = new List<string>(); string? bic = null;
        if (additionalName is not null || accountCurrency is not null) losses.Add("/FII/C078 (additional holder name or account currency is not represented in the invoice model)");
        if (institution is not null)
        {
            if (agency == "17" && IsBic(institution) && (list is null || directory != EdifactDirectory.D22A && list == "25"))
            {
                bic = institution;
                if (list is not null) losses.Add("/FII/C088/1131 (bank identification code-list qualifier is not represented)");
            }
            else losses.Add("/FII/C088 (institution identifier or qualifiers are not mapped to a BIC)");
        }
        var hasExtra = branch is not null || branchList is not null || branchAgency is not null || institutionName is not null || location is not null || country is not null;
        if (hasExtra) losses.Add("/FII/C088 or /FII/3207 (institution details are not represented in the invoice model)");
        var details = institution is null && !hasExtra ? null :
            bic is not null && list is null && !hasExtra ? null : new EdifactInstitution(institution, list, agency, branch, branchList, branchAgency, institutionName, location, country);
        return new BankAccountData(account, name, additionalName, accountCurrency, bic, details, losses);
    }
    internal static bool IsBic(string value)
    {
        if (value.Length is not (8 or 11)) return false;
        return value.Take(6).All(c => c is >= 'A' and <= 'Z') && value.Skip(6).All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');
    }
    internal static string? FormatBankAccount(string? account, string? name, string? additionalName, string? currency, string? bic, EdifactInstitution? details, EdifactDirectory directory)
    {
        var mappedAccount = !string.IsNullOrWhiteSpace(account) && account.Length <= 35 ? account : null;
        var mappedName = !string.IsNullOrWhiteSpace(name) && name.Length <= 35 ? name : null;
        CheckLength(additionalName, 35, "Additional account holder name"); CheckLength(currency, 3, "Account currency");
        var mappedBic = bic is not null && IsBic(bic) ? bic : null;
        if (details is not null)
        {
            if (details.Identifier is null && (details.CodeList is not null || details.Agency is not null) || details.BranchIdentifier is null && (details.BranchCodeList is not null || details.BranchAgency is not null))
                throw new FormatException("Institution and branch qualifiers require their identifiers.");
            CheckLength(details.Identifier, 11, "Institution identifier"); CheckLength(details.CodeList, directory != EdifactDirectory.D22A ? 3 : 17, "Institution code list"); CheckLength(details.Agency, 3, "Institution agency");
            CheckLength(details.BranchIdentifier, 17, "Branch identifier"); CheckLength(details.BranchCodeList, directory != EdifactDirectory.D22A ? 3 : 17, "Branch code list"); CheckLength(details.BranchAgency, 3, "Branch agency");
            CheckLength(details.Name, 70, "Institution name"); CheckLength(details.BranchLocation, 70, "Institution branch location"); CheckLength(details.CountryCode, 3, "Institution country");
        }
        if (mappedAccount is null && mappedName is null && additionalName is null && currency is null && mappedBic is null && details is null) return null;
        var accountComponents = new[] { mappedAccount, mappedName, additionalName, currency };
        var lastAccountComponent = Array.FindLastIndex(accountComponents, value => value is not null);
        var result = "FII+RB+" + string.Join(":", accountComponents.Take(lastAccountComponent + 1).Select(Escape));
        if (details is null) return result + (mappedBic is null ? "" : "+" + mappedBic + "::17");
        var components = new[] { details.Identifier, details.CodeList, details.Agency, details.BranchIdentifier, details.BranchCodeList, details.BranchAgency, details.Name, details.BranchLocation };
        var last = Array.FindLastIndex(components, value => value is not null);
        if (last < 0 && details.CountryCode is null)
            return mappedAccount is null && mappedName is null && additionalName is null && currency is null && mappedBic is null ? null : result + (mappedBic is null ? "" : "+" + mappedBic + "::17");
        if (last >= 0 || details.CountryCode is not null) result += "+" + string.Join(":", components.Take(last + 1).Select(Escape));
        if (details.CountryCode is not null) result += "+" + Escape(details.CountryCode);
        return result;
    }
    internal static IReadOnlyList<InvoiceAdjustment> ReadAdjustments(Cursor cursor, int maximum)
    {
        var result = new List<InvoiceAdjustment>();
        while (cursor.Is("ALC"))
        {
            if (result.Count >= maximum) throw new FormatException("Too many allowance or charge groups.");
            var alc = cursor.Take("ALC"); alc.Shape((1, 0), (2, 1), (5, 0), (5, 3));
            var isCharge = alc.Required(1, 0) switch { "A" => false, "C" => true, _ => throw new FormatException("Unsupported allowance or charge qualifier.") };
            if (isCharge && alc.Optional(2, 1) is not null || !isCharge && alc.Optional(5, 0) is not null)
                throw new FormatException("Allowance or charge reason code uses the wrong code list.");
            var reason = isCharge ? alc.Optional(5, 0) : alc.Optional(2, 1);
            CheckLength(reason, 3, "Allowance or charge reason code");
            var reasonText = alc.Optional(5, 3);
            if (reasonText is not null) { Required(reasonText); CheckLength(reasonText, 35, "Allowance or charge description"); }
            decimal? percent = null, amount = null, basis = null;
            if (cursor.Is("PCD"))
            {
                var pcd = cursor.Take("PCD"); pcd.Shape((1, 0), (1, 1)); pcd.Expect(1, 0, isCharge ? "2" : "1");
                var value = pcd.Required(1, 1); CheckNumericDigits(value, 10, "Adjustment percentage"); percent = Number(value, cursor.DecimalMark);
            }
            while (cursor.Is("MOA"))
            {
                var moa = cursor.Take("MOA"); var code = moa.Get(1, 0); var value = moa.Required(1, 1);
                CheckNumericDigits(value, 18, "Adjustment amount");
                if (code == "8" && amount is null) amount = ReadAmount(moa, "8", cursor.DecimalMark);
                else if (code == "25" && basis is null) basis = ReadAmount(moa, "25", cursor.DecimalMark);
                else throw new FormatException("Unsupported or duplicate allowance or charge amount.");
            }
            string? scheme = null, category = null; decimal? rate = null;
            if (cursor.Is("TAX"))
            {
                var tax = cursor.Take("TAX"); tax.Shape((1, 0), (2, 0), (5, 3), (6, 0)); tax.Expect(1, 0, "7");
                scheme = tax.Required(2, 0); if (scheme != "VAT") throw new FormatException("Only VAT is supported in this bilateral subset.");
                rate = Number(tax.Required(5, 3), cursor.DecimalMark); category = tax.Required(6, 0);
            }
            result.Add(new InvoiceAdjustment(isCharge, amount, basis, percent, reason, reasonText, category, rate, scheme));
        }
        return result;
    }

    internal static void WriteAdjustments(IReadOnlyList<InvoiceAdjustment>? adjustments, int maximum, Action<string> add)
    {
        if (adjustments is null) return;
        if (adjustments.Count > maximum) throw new FormatException("Too many allowance or charge groups.");
        string NumberText(decimal value) => value.ToString("0.############################", Invariant);
        foreach (var adjustment in adjustments)
        {
            if (adjustment is null) throw new FormatException("Allowance or charge must not be null.");
            if (adjustment.IsCharge is not { } charge) continue;
            var code = adjustment.ReasonCode is { Length: > 0 and <= 3 } ? Escape(Required(adjustment.ReasonCode)) : null;
            var text = adjustment.Reason;
            var description = !string.IsNullOrWhiteSpace(text) && text.Length <= 35 ? Escape(text) : null;
            var alc = charge ? "ALC+C" : "ALC+A";
            if (!charge && code is not null) alc += "+:" + code;
            if (charge && (code is not null || description is not null)) alc += "++++" + (code ?? "");
            else if (!charge && description is not null) alc += code is null ? "++++" : "+++";
            if (description is not null) alc += ":::" + description;
            add(alc);
            if (adjustment.Percent is { } percent)
            {
                var value = NumberText(percent); CheckNumericDigits(value, 10, "Adjustment percentage");
                add("PCD+" + (charge ? "2" : "1") + ":" + value);
            }
            if (adjustment.Amount is { } amount)
            {
                var value = NumberText(amount); CheckNumericDigits(value, 18, "Adjustment amount"); add("MOA+8:" + value);
            }
            if (adjustment.BaseAmount is { } basis)
            {
                var value = NumberText(basis); CheckNumericDigits(value, 18, "Adjustment basis"); add("MOA+25:" + value);
            }
            if (adjustment is { TaxSchemeCode: "VAT", TaxCategoryCode: not null, TaxPercent: not null })
                add("TAX+7+VAT+++:::" + NumberText(adjustment.TaxPercent.Value) + "+" + Escape(Required(adjustment.TaxCategoryCode)));
        }
    }
    internal static InvoiceParty ReadParty(Segment segment, string qualifier, EdifactDirectory directory, bool requireName = true)
    {
        if (directory != EdifactDirectory.D22A)
            segment.Shape((1, 0), (2, 0), (2, 2), (4, 0), (5, 0), (5, 1), (5, 2), (6, 0), (7, 0), (8, 0), (9, 0));
        else
            segment.Shape((1, 0), (2, 0), (2, 2), (4, 0), (5, 0), (5, 1), (5, 2), (6, 0), (7, 3), (8, 0), (9, 0));
        segment.Expect(1, 0, qualifier);
        var identifier = segment.Optional(2, 0); var agency = segment.Optional(2, 2);
        if (agency is not (null or "9") || (agency is not null && identifier is null))
            throw new FormatException("Unsupported NAD identifier agency.");
        if (directory != EdifactDirectory.D22A && segment.Optional(7, 0) is not null)
            throw new FormatException("Subdivision identifiers cannot be mapped to a region name in this subset.");
        if (segment.Optional(5, 0) is null && (segment.Optional(5, 1) is not null || segment.Optional(5, 2) is not null))
            throw new FormatException("Additional address lines require the first street line.");
        var party = new InvoiceParty(requireName ? segment.Required(4, 0) : segment.Optional(4, 0), CountryCode: segment.Optional(9, 0), Street: segment.Optional(5, 0),
            AdditionalStreet: segment.Optional(5, 1), ThirdAddressLine: segment.Optional(5, 2), City: segment.Optional(6, 0),
            Region: directory == EdifactDirectory.D22A ? segment.Optional(7, 3) : null, PostalCode: segment.Optional(8, 0),
            PartyGlobalId: agency == "9" ? identifier : null, PartyGlobalScheme: agency == "9" ? "0088" : null,
            PartyLocalId: agency is null ? identifier : null);
        ValidatePartyLengths(party, directory);
        return party;
    }

    internal static InvoiceDelivery ReadDelivery(Cursor cursor, EdifactDirectory directory)
    {
        var party = ReadParty(cursor.Take("NAD"), "DP", directory, requireName: false);
        if (party.Name is not null) Required(party.Name);
        if (party.PartyGlobalId is not null || party.PartyLocalId is not null)
            throw new FormatException("A delivery party identifier cannot be mapped as a location identifier.");
        var address = party.Street is null && party.AdditionalStreet is null && party.ThirdAddressLine is null && party.City is null && party.PostalCode is null && party.Region is null && party.CountryCode is null
            ? null : new InvoicePostalAddress(party.Street, party.AdditionalStreet, party.ThirdAddressLine, party.City, party.PostalCode, party.Region, party.CountryCode);
        string? id = null, scheme = null;
        if (cursor.Is("LOC"))
        {
            var loc = cursor.Take("LOC"); loc.Shape((1, 0), (2, 0), (2, 2)); loc.Expect(1, 0, "7");
            id = loc.Required(2, 0); CheckLength(id, directory != EdifactDirectory.D22A ? 25 : 35, "Delivery location identifier");
            var agency = loc.Optional(2, 2);
            if (agency is not (null or "9")) throw new FormatException("Unsupported delivery location identifier agency.");
            scheme = agency == "9" ? "0088" : null;
        }
        if (party.Name is null && id is null && address is null) throw new FormatException("Delivery party requires a name, identifier or address.");
        return new InvoiceDelivery(party.Name, id, scheme, address);
    }
    internal static void WriteDelivery(InvoiceDelivery delivery, EdifactDirectory directory, Action<string> add)
    {
        var address = delivery.Address;
        var name = delivery.Name; var id = delivery.LocationId;
        name = !string.IsNullOrWhiteSpace(name) && name.Length <= (directory != EdifactDirectory.D22A ? 35 : 70) ? name : null;
        id = !string.IsNullOrWhiteSpace(id) && id.Length <= (directory != EdifactDirectory.D22A ? 25 : 35) && (delivery.LocationScheme is null or "0088") ? id : null;
        var hasAddress = address is not null && (!string.IsNullOrWhiteSpace(address.Street) || !string.IsNullOrWhiteSpace(address.City) ||
            !string.IsNullOrWhiteSpace(address.PostalCode) || !string.IsNullOrWhiteSpace(address.CountryCode) || directory == EdifactDirectory.D22A && !string.IsNullOrWhiteSpace(address.Region));
        if (name is null && id is null && !hasAddress) return;
        var party = new InvoiceParty(name, CountryCode: address?.CountryCode, Street: address?.Street, AdditionalStreet: address?.AdditionalStreet,
            ThirdAddressLine: address?.ThirdAddressLine, City: address?.City, Region: address?.Region, PostalCode: address?.PostalCode);
        add(FormatParty("DP", party, directory, requireName: false));
        if (id is not null) add("LOC+7+" + Escape(id) + (delivery.LocationScheme == "0088" ? "::9" : ""));
    }

    private static InvoicePayee ReadPayee(Segment segment, EdifactDirectory directory)
    {
        segment.Shape((1, 0), (2, 0), (2, 2), (4, 0)); segment.Expect(1, 0, "PE");
        var id = segment.Optional(2, 0); var agency = segment.Optional(2, 2); var name = segment.Optional(4, 0);
        if (name is null && id is null) throw new FormatException("Payee requires a name or identifier.");
        if (agency is not (null or "9") || agency is not null && id is null) throw new FormatException("Unsupported payee identifier agency.");
        if (id is not null) { Required(id); CheckLength(id, 35, "Payee identifier"); }
        if (name is not null) { Required(name); CheckLength(name, directory != EdifactDirectory.D22A ? 35 : 70, "Payee name"); }
        return new InvoicePayee(name, id, agency == "9" ? "0088" : null, null, null);
    }

    private static string? FormatPayee(InvoicePayee payee, EdifactDirectory directory)
    {
        var name = payee.Name; var id = payee.Id;
        name = !string.IsNullOrWhiteSpace(name) && name.Length <= (directory != EdifactDirectory.D22A ? 35 : 70) ? name : null;
        id = !string.IsNullOrWhiteSpace(id) && id.Length <= 35 && (payee.IdScheme is null or "0088") ? id : null;
        if (name is null && id is null) return null;
        return "NAD+PE+" + Escape(id) + (id is not null && payee.IdScheme == "0088" ? "::9" : "") + "++" + Escape(name);
    }

    internal static InvoiceParty ReadPartyDetails(Cursor cursor, InvoiceParty party, EdifactDirectory directory)
    {
        string? vat = null, fiscal = null;
        while (cursor.Is("RFF"))
        {
            var rff = cursor.Take("RFF"); rff.Shape((1, 0), (1, 1));
            var qualifier = rff.Required(1, 0); var value = rff.Required(1, 1);
            CheckLength(value, directory != EdifactDirectory.D22A ? 35 : 70, "Party tax reference");
            if (qualifier == "VA" && vat is null) vat = value;
            else if (qualifier == "FC" && fiscal is null) fiscal = value;
            else throw new FormatException("Unsupported or duplicate party tax reference.");
        }
        string? contact = null, telephone = null, email = null;
        if (cursor.Is("CTA"))
        {
            var cta = cursor.Take("CTA"); cta.Shape((1, 0), (2, 1)); cta.Expect(1, 0, "IC");
            contact = cta.Optional(2, 1);
            if (contact is not null) { Required(contact); CheckLength(contact, directory != EdifactDirectory.D22A ? 35 : 256, "Contact name"); }
            var count = 0;
            while (cursor.Is("COM"))
            {
                if (++count > 5) throw new FormatException("Too many contact communication segments.");
                var com = cursor.Take("COM"); com.Shape((1, 0), (1, 1));
                var value = com.Required(1, 0); CheckLength(value, 512, "Contact communication");
                var qualifier = com.Required(1, 1);
                if (qualifier == "TE" && telephone is null) telephone = value;
                else if (qualifier == "EM" && email is null) email = value;
                else throw new FormatException("Unsupported or duplicate contact communication qualifier.");
            }
            if (contact is null && telephone is null && email is null) throw new FormatException("An empty information contact cannot be mapped.");
        }
        return party with { VatId = vat, TaxRegistrationId = fiscal, TaxRegistrationScheme = fiscal is null ? null : "FC", ContactName = contact, ContactTelephone = telephone, ContactEmail = email };
    }

    internal static void WritePartyDetails(InvoiceParty party, EdifactDirectory directory, Action<string> add)
    {
        var referenceLimit = directory != EdifactDirectory.D22A ? 35 : 70;
        var vat = party.VatId; var fiscal = party.TaxRegistrationId;
        if (!string.IsNullOrWhiteSpace(vat) && vat.Length <= referenceLimit) add("RFF+VA:" + Escape(vat));
        if ((party.TaxRegistrationScheme is null or "FC") && !string.IsNullOrWhiteSpace(fiscal) && fiscal.Length <= referenceLimit)
            add("RFF+FC:" + Escape(fiscal));
        var name = party.ContactName; var telephone = party.ContactTelephone; var email = party.ContactEmail;
        name = !string.IsNullOrWhiteSpace(name) && name.Length <= (directory != EdifactDirectory.D22A ? 35 : 256) ? name : null;
        telephone = !string.IsNullOrWhiteSpace(telephone) && telephone.Length <= 512 ? telephone : null;
        email = !string.IsNullOrWhiteSpace(email) && email.Length <= 512 ? email : null;
        if (name is null && telephone is null && email is null) return;
        add("CTA+IC" + (name is null ? "" : "+:" + Escape(name)));
        if (telephone is not null) add("COM+" + Escape(telephone) + ":TE");
        if (email is not null) add("COM+" + Escape(email) + ":EM");
    }

    internal static void CheckLength(string? value, int maximum, string field)
    {
        if (value is not null && value.Length > maximum) throw new FormatException(field + " exceeds the directory length limit.");
    }
    internal static void CheckNumericDigits(string value, int maximum, string field)
    {
        if (value.Count(char.IsAsciiDigit) > maximum) throw new FormatException(field + " exceeds the directory digit limit.");
    }
    internal static void CheckPriceBase(decimal? quantity, string? unit, EdifactDirectory directory)
    {
        if (quantity is <= 0) throw new FormatException("Price base quantity must be positive.");
        CheckLength(unit, directory != EdifactDirectory.D22A ? 3 : 8, "Price base unit");
    }
    internal static (string? Seller, string? Buyer, string? Standard) ReadItemIdentifiers(Cursor cursor, Segment lin, EdifactDirectory directory)
    {
        lin.Shape((1, 0), (3, 0), (3, 1));
        string? seller = null, buyer = null, standard = null;
        void ReadIdentifier(Segment segment, int element)
        {
            var id = segment.Optional(element, 0); var qualifier = segment.Optional(element, 1);
            if (id is null && qualifier is null) return;
            if (id is null || qualifier is null) throw new FormatException("Item identifier and qualifier must occur together.");
            id = Required(id);
            CheckLength(id, 35, "Item identifier");
            if (qualifier == "SA" && seller is null) seller = id;
            else if (qualifier == "BP" && buyer is null) buyer = id;
            else if (standard is null && ((qualifier == "EN" && id.Length is (8 or 13)) || ((directory is EdifactDirectory.D22A or EdifactDirectory.D01B) && qualifier == "SRV")) && IsGtin(id)) standard = id;
            else throw new FormatException("Unsupported or duplicate item identifier qualifier.");
        }
        ReadIdentifier(lin, 3);
        var count = 0;
        while (cursor.Is("PIA"))
        {
            if (++count > 25) throw new FormatException("Too many PIA segments.");
            var pia = cursor.Take("PIA");
            pia.Shape((1, 0), (2, 0), (2, 1), (3, 0), (3, 1), (4, 0), (4, 1), (5, 0), (5, 1), (6, 0), (6, 1));
            pia.Expect(1, 0, "1");
            if (pia.Optional(2, 0) is null || pia.Optional(2, 1) is null) throw new FormatException("PIA requires an item identifier and qualifier.");
            for (var element = 2; element <= 6; element++) ReadIdentifier(pia, element);
        }
        return (seller, buyer, standard);
    }
    internal static IEnumerable<string> FormatItemIdentifiers(string? seller, string? buyer, string? standard, string? scheme, EdifactDirectory directory)
    {
        if (seller is not null) { CheckLength(seller, 35, "Item identifier"); yield return "PIA+1+" + Escape(Required(seller)) + ":SA"; }
        if (buyer is not null) { CheckLength(buyer, 35, "Item identifier"); yield return "PIA+1+" + Escape(Required(buyer)) + ":BP"; }
        if (scheme == "0160" && standard is not null && IsGtin(standard) && ((directory is EdifactDirectory.D22A or EdifactDirectory.D01B) || standard.Length is 8 or 13))
            yield return "PIA+1+" + standard + ":" + (directory == EdifactDirectory.D96A ? "EN" : "SRV");
    }
    internal static bool IsGtin(string value)
    {
        if (value.Length is not (8 or 12 or 13 or 14) || !value.All(char.IsAsciiDigit)) return false;
        var sum = 0; var weight = 3;
        for (var i = value.Length - 2; i >= 0; i--) { sum += (value[i] - '0') * weight; weight = 4 - weight; }
        return (10 - sum % 10) % 10 == value[^1] - '0';
    }
    internal static void CheckLineId(string value, EdifactDirectory directory)
    {
        CheckLength(value, 6, "Line identifier");
        if (directory != EdifactDirectory.D22A && !value.All(char.IsAsciiDigit))
            throw new FormatException("This directory subset requires numeric line identifiers.");
    }
    private static void ValidatePartyLengths(InvoiceParty party, EdifactDirectory directory)
    {
        CheckLength(party.Name, directory != EdifactDirectory.D22A ? 35 : 70, "Party name");
        CheckLength(party.PartyGlobalId, 35, "Party identifier"); CheckLength(party.PartyLocalId, 35, "Party identifier");
        var streetLimit = directory != EdifactDirectory.D22A ? 35 : 256;
        CheckLength(party.Street, streetLimit, "Street"); CheckLength(party.AdditionalStreet, streetLimit, "Additional street"); CheckLength(party.ThirdAddressLine, streetLimit, "Third address line");
        CheckLength(party.City, 35, "City"); CheckLength(party.PostalCode, directory != EdifactDirectory.D22A ? 9 : 17, "Postal code");
        CheckLength(party.CountryCode, 3, "Country code");
        if (directory == EdifactDirectory.D22A) CheckLength(party.Region, 70, "Region name");
    }

    internal static void ValidateComparisonInputs(InvoiceDocument document)
    {
        var sellerIds = document.Seller?.AdditionalIdentifiers;
        var buyerIds = document.Buyer?.AdditionalIdentifiers;
        if (document.AdditionalInvoiceReferences is null || document.AdditionalInvoiceReferences.Any(x => x is null) ||
            document.AdditionalNotes is null || document.AdditionalNotes.Any(x => x is null) ||
            document.AdditionalNoteSubjectCodes is null || (document.Note is null && document.AdditionalNotes.Count != 0) ||
            (document.AdditionalNoteSubjectCodes.Count != 0 && document.AdditionalNoteSubjectCodes.Count != document.AdditionalNotes.Count) ||
            sellerIds is null || buyerIds is null || sellerIds.Any(x => x is null) || buyerIds.Any(x => x is null))
            throw new FormatException("Invoice note and party identifier collections must be present and consistent.");
    }

    internal static (string Subject, string Text) ReadNote(Segment segment, EdifactDirectory directory)
    {
        segment.Shape((1, 0), (4, 0));
        var subject = segment.Required(1, 0); var text = segment.Required(4, 0);
        ValidateNote(subject, text, directory);
        return (subject, text);
    }
    internal static string FormatNote(string subject, string text, EdifactDirectory directory)
    {
        ValidateNote(subject, text, directory);
        return "FTX+" + Escape(subject) + "+++" + Escape(text);
    }
    private static void ValidateNote(string subject, string text, EdifactDirectory directory)
    {
        if (subject.Length != 3 || !subject.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9'))
            throw new FormatException("Note subject must be three uppercase letters or digits.");
        if (string.IsNullOrWhiteSpace(text) || text.Length > (directory != EdifactDirectory.D22A ? 70 : 512))
            throw new FormatException("Note text is empty or exceeds the directory component limit.");
    }

    internal static string FormatParty(string qualifier, InvoiceParty party, EdifactDirectory directory, bool requireName = true)
    {
        ValidatePartyLengths(party, directory);
        string id = "";
        if (party.PartyGlobalId is not null && party.PartyGlobalScheme == "0088") id = Escape(Required(party.PartyGlobalId)) + "::9";
        else if (party.PartyLocalId is not null) id = Escape(Required(party.PartyLocalId));
        var street = Escape(party.Street);
        if (party.Street is not null && (party.AdditionalStreet is not null || party.ThirdAddressLine is not null))
            street += ":" + Escape(party.AdditionalStreet) + (party.ThirdAddressLine is null ? "" : ":" + Escape(party.ThirdAddressLine));
        var region = directory == EdifactDirectory.D22A && party.Region is not null ? ":::" + Escape(party.Region) : "";
        return "NAD+" + qualifier + "+" + id + "++" + Escape(requireName ? Required(party.Name) : party.Name) + "+" + street + "+" + Escape(party.City) + "+" + region + "+" + Escape(party.PostalCode) + "+" + Escape(party.CountryCode);
    }

    internal sealed class Segment(List<List<string>> values)
    {
        public string Tag => Get(0, 0);
        public IReadOnlyList<List<string>> Values => values;
        public string Get(int element, int component) => element < values.Count && component < values[element].Count ? values[element][component] : "";
        public string? Optional(int element, int component) => Get(element, component) is { Length: > 0 } value ? value : null;
        public string Required(int element, int component) => EdifactInvoic.Required(Get(element, component));
        public void Expect(int element, int component, string value)
        {
            if (Get(element, component) != value) throw new FormatException("Unexpected value in " + Tag + ".");
        }
        public void Shape(params (int Element, int Component)[] allowed)
        {
            for (var e = 1; e < values.Count; e++)
                for (var c = 0; c < values[e].Count; c++)
                    if (values[e][c].Length != 0 && !allowed.Contains((e, c)))
                        throw new FormatException("Unsupported data in " + Tag + " element " + e.ToString(Invariant) + ", component " + (c + 1).ToString(Invariant) + ".");
            if (values[0].Count != 1) throw new FormatException("Invalid segment tag.");
        }
    }
    internal sealed class Cursor((List<Segment> Segments, char DecimalMark) input)
    {
        public int Position { get; private set; }
        public char DecimalMark => input.DecimalMark;
        public bool Is(string tag) => Position < input.Segments.Count && input.Segments[Position].Tag == tag;
        public bool IsParty(string qualifier) => Is("NAD") && input.Segments[Position].Get(1, 0) == qualifier;
        public Segment Take(string tag)
        {
            if (!Is(tag)) throw new FormatException("Expected " + tag + " at segment " + (Position + 1).ToString(Invariant) + "; unsupported or missing segment.");
            return input.Segments[Position++];
        }
        public void End() { if (Position != input.Segments.Count) throw new FormatException("Unexpected segment after UNZ."); }
    }

    internal static (List<Segment> Segments, char DecimalMark) Tokenize(byte[] data)
    {
        if (data.Length == 0 || data.Length > MaxBytes) throw new FormatException("Interchange is empty or exceeds the byte limit.");
        var text = Latin1.GetString(data);
        char component = ':', element = '+', decimalMark = '.', release = '?', terminator = '\'';
        var position = 0;
        if (text.StartsWith("UNA", StringComparison.Ordinal))
        {
            if (text.Length < 9) throw new FormatException("Truncated UNA.");
            component = text[3]; element = text[4]; decimalMark = text[5]; release = text[6]; terminator = text[8];
            if (text[7] != ' ') throw new FormatException("Syntax 3 UNA reserved character must be a space.");
            position = 9;
        }
        var delimiters = new[] { component, element, decimalMark, release, terminator };
        if (delimiters.Distinct().Count() != delimiters.Length || delimiters.Any(c => c <= ' ' || c > '~') || decimalMark is not ('.' or ','))
            throw new FormatException("Invalid UNA service characters.");
        var segments = new List<Segment>();
        var values = new List<List<string>> { new() }; var token = new StringBuilder();
        var inSegment = false; var escaped = false; var componentCount = 0;
        void EndComponent()
        {
            if (++componentCount > 100_000 || values[^1].Count >= 20 || token.Length > 4096) throw new FormatException("Segment component limit exceeded.");
            values[^1].Add(token.ToString()); token.Clear();
        }
        for (; position < text.Length; position++)
        {
            var c = text[position];
            if (!inSegment && c is '\r' or '\n') continue;
            if (c is < ' ' or >= '\u007f' and < '\u00a0') throw new FormatException("Character outside supported UNOC repertoire.");
            inSegment = true;
            if (escaped)
            {
                if (!delimiters.Contains(c)) throw new FormatException("Release character precedes a non-service character.");
                token.Append(c); escaped = false; continue;
            }
            if (c == release) { escaped = true; continue; }
            if (c == component) { EndComponent(); continue; }
            if (c == element) { EndComponent(); if (values.Count >= 50) throw new FormatException("Segment element limit exceeded."); values.Add(new List<string>()); continue; }
            if (c == terminator)
            {
                EndComponent();
                if (values[0].Count != 1 || values[0][0].Length != 3 || !values[0][0].All(ch => ch is >= 'A' and <= 'Z'))
                    throw new FormatException("Invalid segment tag.");
                if (segments.Count >= MaxSegments) throw new FormatException("Too many segments.");
                segments.Add(new Segment(values)); values = new List<List<string>> { new() }; inSegment = false; continue;
            }
            token.Append(c);
            if (token.Length > 4096) throw new FormatException("Segment component limit exceeded.");
        }
        if (inSegment || escaped) throw new FormatException("Unterminated segment or release character.");
        VerifyWithEdiNet(text, segments);
        return (segments, decimalMark);
    }

    private static void VerifyWithEdiNet(string text, IReadOnlyList<Segment> expected)
    {
        try
        {
            using var reader = new EdiTextReader(new StringReader(text), EdiGrammar.NewEdiFact());
            var actual = new List<List<string>>();
            while (reader.Read())
            {
                if (reader.TokenType == EdiToken.SegmentName)
                    actual.Add(new List<string> { (string)reader.Value });
                else if (reader.TokenType == EdiToken.String && reader.Value is string value && value.Length != 0)
                {
                    if (actual.Count == 0) throw new FormatException("EDI.Net returned a value outside a segment.");
                    actual[^1].Add(value);
                }
            }
            if (actual.Count != expected.Count) throw new FormatException("EDI.Net disagrees about the segment count.");
            for (var i = 0; i < expected.Count; i++)
            {
                var fields = expected[i].Values.SelectMany(x => x).Where(x => x.Length != 0);
                if (!actual[i].SequenceEqual(fields, StringComparer.Ordinal))
                    throw new FormatException("EDI.Net disagrees about segment " + (i + 1).ToString(Invariant) + ".");
            }
        }
        catch (EdiException ex) { throw new FormatException("EDI.Net rejected the interchange: " + ex.Message, ex); }
    }

    internal static byte[] WriteWithEdiNet(IReadOnlyList<Segment> segments)
    {
        try
        {
            var output = new StringBuilder();
            using (var writer = new EdiTextWriter(new StringWriter(output, Invariant), EdiGrammar.NewEdiFact()))
            {
                writer.WriteServiceStringAdvice();
                foreach (var segment in segments)
                {
                    writer.WriteSegmentName(segment.Tag);
                    for (var element = 1; element < segment.Values.Count; element++)
                    {
                        if (element > 1) writer.WriteToken(EdiToken.ElementStart);
                        foreach (var component in segment.Values[element])
                        {
                            if (component.Length == 0) writer.WriteNull();
                            else writer.WriteValue(component);
                        }
                    }
                }
            }
            if (output.Length > MaxBytes) throw new FormatException("Interchange exceeds the byte limit.");
            return Latin1.GetBytes(output.ToString());
        }
        catch (EdiException ex) { throw new FormatException("EDI.Net could not write the interchange: " + ex.Message, ex); }
    }

}
