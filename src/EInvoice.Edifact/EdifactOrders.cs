using System.Globalization;
using System.Text;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;
using static EInvoice.SDK.Edifact.EdifactInvoic;

namespace EInvoice.SDK.Edifact;

/// <summary>A purchase order subset independent of the invoice model.</summary>
public sealed record PurchaseOrder
{
    public string? Id { get; init; }
    public DateOnly? IssueDate { get; init; }
    public DateOnly? DeliveryDate { get; init; }
    public string? CurrencyCode { get; init; }
    public InvoiceParty? Seller { get; init; }
    public InvoiceParty? Buyer { get; init; }
    public InvoiceDelivery? Delivery { get; init; }
    public string? ContractReference { get; init; }
    public DateOnly? ContractReferenceDate { get; init; }
    public string? SellerOrderReference { get; init; }
    public DateOnly? SellerOrderReferenceDate { get; init; }
    public string? ProjectReference { get; init; }
    public DateOnly? ProjectReferenceDate { get; init; }
    public string? PaymentMeansCode { get; init; }
    public string? PaymentReference { get; init; }
    public DateOnly? PaymentReferenceDate { get; init; }
    public string? PaymentTerms { get; init; }
    /// <summary>Unqualified seller account identifier; the directory does not identify its scheme.</summary>
    public string? PaymentAccountId { get; init; }
    public string? PaymentAccountName { get; init; }
    public string? PaymentAccountAdditionalName { get; init; }
    public string? PaymentAccountCurrency { get; init; }
    /// <summary>Seller financial institution BIC, when identified by the S.W.I.F.T. agency.</summary>
    public string? PaymentInstitutionBic { get; init; }
    /// <summary>Additional or non-BIC institution and branch details, retaining their qualifiers.</summary>
    public EdifactInstitution? PaymentInstitution { get; init; }
    public string? Note { get; init; }
    public IReadOnlyList<InvoiceAdjustment> Adjustments { get; init; } = Array.Empty<InvoiceAdjustment>();
    public IReadOnlyList<PurchaseOrderLine> Lines { get; init; } = Array.Empty<PurchaseOrderLine>();
}
public sealed record PurchaseOrderLine(string? Id, string? Description, decimal? Quantity, string? UnitCode, decimal? UnitPrice, string? Note = null, decimal? PriceBaseQuantity = null, string? PriceBaseUnitCode = null, string? SellerItemId = null, string? BuyerItemId = null, DateOnly? RequestedDeliveryDate = null, IReadOnlyList<InvoiceAdjustment>? Adjustments = null, string? StandardItemId = null, string? StandardItemScheme = null, string? OriginCountryCode = null);
public sealed record EdifactOrderReadResult(PurchaseOrder? Order, EdifactEnvelope? Envelope, IReadOnlyList<string> Losses, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Order is not null && Issues.Count == 0;
}

/// <summary>Read and write bounded ORDERS subsets for D96A, D22A and D01B EAN010.</summary>
public static class EdifactOrders
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static EdifactOrderReadResult Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var segments = Tokenize(data);
            var cursor = new Cursor(segments);
            var losses = new List<string>();
            var unb = cursor.Take("UNB");
            unb.Expect(1, 0, "UNOC"); unb.Expect(1, 1, "3");
            var date = unb.Required(4, 0); var time = unb.Required(4, 1);
            if (date.Length != 6 || time.Length != 4 || !int.TryParse(date.AsSpan(0, 2), NumberStyles.None, Inv, out var year) ||
                !DateTime.TryParseExact((year >= 50 ? "19" : "20") + date + time, "yyyyMMddHHmm", Inv, DateTimeStyles.None, out var prepared))
                throw new FormatException("Invalid UNB preparation date or time.");
            var sender = unb.Required(2, 0); var recipient = unb.Required(3, 0); var interchange = unb.Required(5, 0);
            var unh = cursor.Take("UNH");
            unh.Expect(2, 0, "ORDERS"); unh.Expect(2, 1, "D"); unh.Expect(2, 3, "UN");
            var directory = unh.Required(2, 2) switch { "96A" => EdifactDirectory.D96A, "22A" => EdifactDirectory.D22A, "01B" => EdifactDirectory.D01B, _ => throw new FormatException("Unsupported ORDERS directory.") };
            var ean = directory == EdifactDirectory.D01B;
            if (ean)
            {
                unb.Shape((1, 0), (1, 1), (2, 0), (2, 1), (2, 2), (3, 0), (3, 1), (3, 2), (4, 0), (4, 1), (5, 0), (7, 0), (8, 0), (9, 0), (10, 0), (11, 0));
                unh.Shape((1, 0), (2, 0), (2, 1), (2, 2), (2, 3), (2, 4), (3, 0), (4, 0), (4, 1));
                unh.Expect(2, 4, "EAN010"); CheckInterchangeQualifier(sender, unb.Optional(2, 1)); CheckInterchangeQualifier(recipient, unb.Optional(3, 1));
            }
            else
            {
                unb.Shape((1, 0), (1, 1), (2, 0), (3, 0), (4, 0), (4, 1), (5, 0));
                unh.Shape((1, 0), (2, 0), (2, 1), (2, 2), (2, 3));
            }
            var message = unh.Required(1, 0); var messageStart = cursor.Position - 1;
            var bgm = cursor.Take("BGM");
            if (ean) bgm.Shape((1, 0), (1, 2), (1, 3), (2, 0), (3, 0)); else bgm.Shape((1, 0), (2, 0), (3, 0));
            bgm.Expect(1, 0, "220"); bgm.Expect(3, 0, "9");
            if (bgm.Optional(1, 2) is not null || bgm.Optional(1, 3) is not null) losses.Add("/BGM/C002 (document classification details are not represented in the order model)");
            var id = bgm.Required(2, 0); CheckLength(id, directory != EdifactDirectory.D22A ? 35 : 70, "Document identifier"); var issue = ReadDate(cursor.Take("DTM"), "137");
            DateOnly? delivery = null;
            if (cursor.Is("DTM")) delivery = ReadDate(cursor.Take("DTM"), "2");
            string? paymentMeans = null;
            if (cursor.Is("PAI"))
            {
                var pai = cursor.Take("PAI"); pai.Shape((1, 2)); paymentMeans = pai.Required(1, 2); CheckLength(paymentMeans, 3, "Payment means code");
            }
            string? note = null, paymentTerms = null;
            while (cursor.Is("FTX"))
            {
                var headerNote = ReadNote(cursor.Take("FTX"), directory);
                if (headerNote.Subject == "AAI" && note is null) note = headerNote.Text;
                else if (headerNote.Subject == "PMT" && paymentTerms is null) paymentTerms = headerNote.Text;
                else throw new FormatException("Unsupported or duplicate order note subject.");
            }
            var references = new Dictionary<string, string>(StringComparer.Ordinal);
            var referenceDates = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
            while (cursor.Is("RFF"))
            {
                var rff = cursor.Take("RFF"); rff.Shape((1, 0), (1, 1)); var qualifier = rff.Required(1, 0); CheckLength(rff.Required(1, 1), directory != EdifactDirectory.D22A ? 35 : 70, "Reference identifier");
                if (qualifier is not ("CT" or "VN" or "AEP" or "PQ") || !references.TryAdd(qualifier, rff.Required(1, 1)))
                    throw new FormatException("Unsupported or duplicate order reference.");
                if (ean && cursor.Is("DTM")) referenceDates.Add(qualifier, ReadDate(cursor.Take("DTM"), "171"));
            }
            InvoiceParty? seller = null, buyer = null;
            var bank = EmptyBank;
            for (var i = 0; i < 2; i++)
            {
                var nad = cursor.Take("NAD"); var role = nad.Required(1, 0);
                if (!ean && role != (i == 0 ? "SU" : "BY")) throw new FormatException("Unexpected party order.");
                if (role == "SU" && seller is null)
                {
                    seller = ReadParty(nad, role, directory, requireName: !ean);
                    if (cursor.Is("FII")) bank = ReadBankAccount(cursor.Take("FII"), directory);
                    seller = ReadPartyDetails(cursor, seller, directory);
                }
                else if (role == "BY" && buyer is null) buyer = ReadPartyDetails(cursor, ReadParty(nad, role, directory, requireName: !ean), directory);
                else throw new FormatException("Seller and buyer parties are required exactly once.");
            }
            if (seller is null || buyer is null) throw new FormatException("Seller and buyer are required.");
            if (ean) { CheckEancomParty(seller); CheckEancomParty(buyer); }
            var deliveryParty = cursor.IsParty("DP") ? ReadDelivery(cursor, directory) : null;
            string? currency = null;
            if (cursor.Is("CUX") || !ean)
            {
                var cux = cursor.Take("CUX"); cux.Shape((1, 0), (1, 1), (1, 2)); cux.Expect(1, 0, "2"); cux.Expect(1, 2, ean ? "9" : "4");
                currency = cux.Required(1, 1);
                if (ean && (currency.Length != 3 || !currency.All(c => c is >= 'A' and <= 'Z'))) throw new FormatException("Order currency must be a three-letter uppercase code.");
            }
            var adjustments = ReadAdjustments(cursor, directory == EdifactDirectory.D96A ? 15 : 99); var lines = new List<PurchaseOrderLine>();
            while (cursor.Is("LIN"))
            {
                var lin = cursor.Take("LIN"); var lineId = lin.Required(1, 0); CheckLineId(lineId, directory);
                var (sellerItem, buyerItem, standardItem) = ean ? ReadEanItems(cursor, lin, losses, lines.Count) : ReadItemIdentifiers(cursor, lin, directory);
                string? description = null, unit = null; decimal? quantity = null;
                if (cursor.Is("IMD") || !ean) { var imd = cursor.Take("IMD"); imd.Shape((1, 0), (3, 3)); imd.Expect(1, 0, "F"); description = imd.Required(3, 3); CheckLength(description, directory != EdifactDirectory.D22A ? 35 : 256, "Item description"); }
                if (cursor.Is("QTY") || !ean) { var qty = cursor.Take("QTY"); qty.Shape((1, 0), (1, 1), (1, 2)); qty.Expect(1, 0, "21"); quantity = Number(qty.Required(1, 1), cursor.DecimalMark); unit = ean ? qty.Optional(1, 2) : qty.Required(1, 2); }
                var origin = cursor.Is("ALI") ? ReadOrigin(cursor.Take("ALI")) : null;
                DateOnly? requestedDelivery = cursor.Is("DTM") ? ReadDate(cursor.Take("DTM"), "2") : null;
                string? lineNote = null;
                if (cursor.Is("FTX"))
                {
                    var parsedNote = ReadNote(cursor.Take("FTX"), directory);
                    if (parsedNote.Subject != "AAI") throw new FormatException("Only AAI order line notes are supported.");
                    lineNote = parsedNote.Text;
                }
                decimal? price = null, priceBase = null; string? priceBaseUnit = null;
                if (cursor.Is("PRI"))
                {
                    var pri = cursor.Take("PRI"); if (ean) pri.Shape((1, 0), (1, 1), (1, 3), (1, 4), (1, 5)); else pri.Shape((1, 0), (1, 1), (1, 4), (1, 5)); pri.Expect(1, 0, "AAA");
                    if (pri.Optional(1, 3) is not null) losses.Add("/Lines/" + lines.Count.ToString(Inv) + "/PRI/5387 (price type is not represented in the order model)");
                    price = Number(pri.Required(1, 1), cursor.DecimalMark);
                    var baseText = pri.Optional(1, 4);
                    if (baseText is not null) { CheckNumericDigits(baseText, 9, "Price base quantity"); priceBase = Number(baseText, cursor.DecimalMark); }
                    priceBaseUnit = pri.Optional(1, 5);
                    if (priceBase is null && priceBaseUnit is not null) throw new FormatException("Price base unit requires a price base quantity.");
                    CheckPriceBase(priceBase, priceBaseUnit, directory);
                }
                var lineAdjustments = ReadAdjustments(cursor, 99);
                lines.Add(new PurchaseOrderLine(lineId, description, quantity, unit, price, lineNote, priceBase, priceBaseUnit, sellerItem, buyerItem, requestedDelivery, lineAdjustments, standardItem, standardItem is null ? null : "0160", origin));
            }
            if (lines.Count == 0) throw new FormatException("At least one order line is required.");
            var uns = cursor.Take("UNS"); uns.Shape((1, 0)); uns.Expect(1, 0, "S");
            if (cursor.Is("CNT") || !ean)
            {
                var cnt = cursor.Take("CNT"); cnt.Shape((1, 0), (1, 1)); cnt.Expect(1, 0, "2");
                if (!int.TryParse(cnt.Required(1, 1), NumberStyles.None, Inv, out var lineCount) || lineCount != lines.Count) throw new FormatException("CNT line count does not match the order.");
                if (ean) losses.Add("/CNT/2 (summary count is not represented in the order model)");
            }
            var unt = cursor.Take("UNT"); unt.Shape((1, 0), (2, 0));
            if (!int.TryParse(unt.Required(1, 0), NumberStyles.None, Inv, out var count) || count != cursor.Position - messageStart)
                throw new FormatException("UNT segment count does not match the message.");
            unt.Expect(2, 0, message); var unz = cursor.Take("UNZ"); unz.Shape((1, 0), (2, 0)); unz.Expect(1, 0, "1"); unz.Expect(2, 0, interchange); cursor.End();
            var order = new PurchaseOrder { Id = id, IssueDate = issue, DeliveryDate = delivery, CurrencyCode = currency, Seller = seller, Buyer = buyer, Delivery = deliveryParty,
                ContractReference = references.GetValueOrDefault("CT"), ContractReferenceDate = referenceDates.TryGetValue("CT", out var ctDate) ? ctDate : null, SellerOrderReference = references.GetValueOrDefault("VN"), SellerOrderReferenceDate = referenceDates.TryGetValue("VN", out var vnDate) ? vnDate : null, ProjectReference = references.GetValueOrDefault("AEP"), ProjectReferenceDate = referenceDates.TryGetValue("AEP", out var aepDate) ? aepDate : null, PaymentReference = references.GetValueOrDefault("PQ"), PaymentReferenceDate = referenceDates.TryGetValue("PQ", out var pqDate) ? pqDate : null, PaymentTerms = paymentTerms, PaymentMeansCode = paymentMeans, PaymentAccountId = bank.Account, PaymentAccountName = bank.Name, PaymentAccountAdditionalName = bank.AdditionalName, PaymentAccountCurrency = bank.Currency, PaymentInstitutionBic = bank.Bic, PaymentInstitution = bank.Details, Note = note, Adjustments = adjustments, Lines = lines };
            var envelope = new EdifactEnvelope(sender, recipient, prepared, interchange, message, directory);
            if (ean)
            {
                envelope = envelope with { AssociationCode = "EAN010", SenderQualifier = unb.Optional(2, 1), RecipientQualifier = unb.Optional(3, 1), SenderRoutingAddress = unb.Optional(2, 2), RecipientRoutingAddress = unb.Optional(3, 2), ApplicationReference = unb.Optional(7, 0), ProcessingPriority = unb.Optional(8, 0), AcknowledgementRequest = unb.Optional(9, 0), CommunicationsAgreement = unb.Optional(10, 0), TestIndicator = unb.Optional(11, 0), CommonAccessReference = unh.Optional(3, 0), TransferSequence = unh.Optional(4, 0), TransferIndicator = unh.Optional(4, 1) };
                var serviceIssues = new List<Issue>();
                foreach (var service in segments.Segments.Where(x => x.Tag is "UNB" or "UNH" or "UNS" or "UNT" or "UNZ"))
                    EdifactServiceSyntax.Validate(new EdifactSegment(service.Tag, service.Values.Skip(1).Select(e => (IReadOnlyList<string>)e.ToArray()).ToArray()), cursor.DecimalMark, serviceIssues);
                var error = serviceIssues.FirstOrDefault(x => x.Severity == "error");
                if (error is not null) throw new FormatException(error.Message);
            }
            return new(order, envelope, losses, Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return new(null, null, Array.Empty<string>(), [new Issue("edifact", "error", ex.Message)]);
        }
    }

    public static EdifactWriteResult Write(PurchaseOrder order, EdifactEnvelope envelope, bool allowLossy = false)
    {
        ArgumentNullException.ThrowIfNull(order); ArgumentNullException.ThrowIfNull(envelope);
        try
        {
            if (envelope.Directory is not (EdifactDirectory.D96A or EdifactDirectory.D22A or EdifactDirectory.D01B)) throw new FormatException("Unsupported ORDERS directory.");
            var ean = envelope.Directory == EdifactDirectory.D01B;
            if (ean)
            {
                if (envelope.AssociationCode != "EAN010") throw new FormatException("D01B ORDERS requires the EAN010 association code.");
                CheckInterchangeQualifier(envelope.Sender, envelope.SenderQualifier); CheckInterchangeQualifier(envelope.Recipient, envelope.RecipientQualifier);
                CheckLength(Required(envelope.MessageReference), 14, "Message reference"); CheckLength(Required(envelope.InterchangeReference), 14, "Interchange reference");
            }
            else if (envelope.AssociationCode is not null || envelope.SenderQualifier is not null || envelope.RecipientQualifier is not null || EdifactRaw.HasExtendedEnvelope(envelope)) throw new FormatException("Typed bilateral ORDERS generation does not support envelope qualifiers.");
            if (envelope.PreparationTime.Kind != DateTimeKind.Unspecified || envelope.PreparationTime.Year is < 1950 or > 2049 || envelope.PreparationTime.Ticks % TimeSpan.TicksPerMinute != 0)
                throw new FormatException("UNB preparation time must be timezone-free and a whole minute between 1950 and 2049.");
            if (order.Id is null || order.IssueDate is null || (!ean && order.CurrencyCode is null) || order.Seller is null || order.Buyer is null || order.Lines is null || order.Lines.Count == 0)
                throw new FormatException("Order ID, issue date, seller, buyer and lines are required; bilateral profiles also require currency.");
            CheckLength(order.Id, envelope.Directory != EdifactDirectory.D22A ? 35 : 70, "Document identifier");
            if (ean) { CheckEancomParty(order.Seller); CheckEancomParty(order.Buyer); }
            if (ean && order.CurrencyCode is { } currency && (currency.Length != 3 || !currency.All(c => c is >= 'A' and <= 'Z'))) throw new FormatException("Order currency must be a three-letter uppercase code.");
            var segments = new List<string>(); var size = 9;
            void Add(string segment) { size += segment.Length + 1; if (size > 2_000_000 || segments.Count >= 20_000) throw new FormatException("Interchange exceeds the size limit."); segments.Add(segment); }
            string E(string? value) => Escape(value);
            void Date(string code, DateOnly date) => Add("DTM+" + code + ":" + date.ToString("yyyyMMdd", Inv) + ":102");
            void Reference(string code, string? value, DateOnly? referenceDate)
            {
                if (referenceDate is not null && value is null) throw new FormatException("A reference date requires its reference.");
                if (value is not null) { CheckLength(value, envelope.Directory != EdifactDirectory.D22A ? 35 : 70, "Reference identifier"); Add("RFF+" + code + ":" + E(Required(value))); if (ean && referenceDate is { } d) Date("171", d); }
            }
            void Party(string code, InvoiceParty party) => Add(FormatParty(code, party, envelope.Directory, requireName: !ean));
            string PartyAddress(string value, string? qualifier, string? route) => E(Required(value)) + (qualifier is not null || route is not null ? ":" + E(qualifier) : "") + (route is null ? "" : ":" + E(route));
            var unb = new List<string> { "UNB", "UNOC:3", PartyAddress(envelope.Sender, envelope.SenderQualifier, envelope.SenderRoutingAddress), PartyAddress(envelope.Recipient, envelope.RecipientQualifier, envelope.RecipientRoutingAddress), envelope.PreparationTime.ToString("yyMMdd:HHmm", Inv), E(Required(envelope.InterchangeReference)), "", E(envelope.ApplicationReference), E(envelope.ProcessingPriority), E(envelope.AcknowledgementRequest), E(envelope.CommunicationsAgreement), E(envelope.TestIndicator) };
            while (unb[^1].Length == 0) unb.RemoveAt(unb.Count - 1);
            Add(string.Join("+", unb));
            var identity = envelope.Directory switch { EdifactDirectory.D96A => "96A:UN", EdifactDirectory.D22A => "22A:UN", _ => "01B:UN:EAN010" };
            if (envelope.TransferSequence is null && envelope.TransferIndicator is not null) throw new FormatException("A transfer indicator requires a sequence number.");
            var unh = "UNH+" + E(Required(envelope.MessageReference)) + "+ORDERS:D:" + identity;
            if (envelope.CommonAccessReference is not null || envelope.TransferSequence is not null) unh += "+" + E(envelope.CommonAccessReference);
            if (envelope.TransferSequence is not null) unh += "+" + E(envelope.TransferSequence) + (envelope.TransferIndicator is null ? "" : ":" + E(envelope.TransferIndicator));
            Add(unh);
            Add("BGM+220+" + E(Required(order.Id)) + "+9"); Date("137", order.IssueDate.Value);
            if (order.DeliveryDate is { } delivery) Date("2", delivery);
            if (order.PaymentMeansCode is { } paymentMeans) { CheckLength(paymentMeans, 3, "Payment means code"); Add("PAI+::" + E(Required(paymentMeans))); }
            if (order.Note is not null) Add(FormatNote("AAI", order.Note, envelope.Directory));
            var paymentTerms = order.PaymentTerms;
            if (!string.IsNullOrWhiteSpace(paymentTerms) && paymentTerms.Length <= (envelope.Directory != EdifactDirectory.D22A ? 70 : 512)) Add(FormatNote("PMT", paymentTerms, envelope.Directory));
            Reference("CT", order.ContractReference, order.ContractReferenceDate); Reference("VN", order.SellerOrderReference, order.SellerOrderReferenceDate); Reference("AEP", order.ProjectReference, order.ProjectReferenceDate); Reference("PQ", order.PaymentReference, order.PaymentReferenceDate);
            Party("SU", order.Seller);
            if (FormatBankAccount(order.PaymentAccountId, order.PaymentAccountName, order.PaymentAccountAdditionalName, order.PaymentAccountCurrency, order.PaymentInstitutionBic, order.PaymentInstitution, envelope.Directory) is { } bank) Add(bank);
            WritePartyDetails(order.Seller, envelope.Directory, Add);
            Party("BY", order.Buyer); WritePartyDetails(order.Buyer, envelope.Directory, Add);
            if (order.Delivery is { } deliveryParty) WriteDelivery(deliveryParty, envelope.Directory, Add);
            if (order.CurrencyCode is not null) Add("CUX+2:" + E(Required(order.CurrencyCode)) + (ean ? ":9" : ":4"));
            WriteAdjustments(order.Adjustments, envelope.Directory == EdifactDirectory.D96A ? 15 : 99, Add);
            foreach (var line in order.Lines)
            {
                if (line is null || (!ean && (line.Quantity is null || line.Description is null || line.UnitCode is null))) throw new FormatException("Each order line requires an ID; bilateral lines also require description, quantity and unit.");
                var lineId = Required(line.Id); var description = line.Description;
                CheckLineId(lineId, envelope.Directory); CheckLength(description, envelope.Directory != EdifactDirectory.D22A ? 35 : 256, "Item description");
                var gtin = ean && line.StandardItemId is not null && line.StandardItemScheme == "0160" && IsGtin(line.StandardItemId) ? line.StandardItemId : null;
                Add("LIN+" + E(lineId) + (gtin is null ? "" : "++" + gtin + ":SRV"));
                if (ean)
                {
                    if (line.SellerItemId is not null) { CheckLength(line.SellerItemId, 35, "Item identifier"); Add("PIA+1+" + E(Required(line.SellerItemId)) + ":SA"); }
                    if (line.BuyerItemId is not null) { CheckLength(line.BuyerItemId, 35, "Item identifier"); Add("PIA+1+" + E(Required(line.BuyerItemId)) + ":IN"); }
                }
                else foreach (var itemSegment in FormatItemIdentifiers(line.SellerItemId, line.BuyerItemId, line.StandardItemId, line.StandardItemScheme, envelope.Directory)) Add(itemSegment);
                if (description is not null) Add("IMD+F++:::" + E(Required(description)));
                if (line.Quantity is { } quantity) Add("QTY+21:" + quantity.ToString("0.############################", Inv) + (line.UnitCode is null ? "" : ":" + E(Required(line.UnitCode))));
                if (line.OriginCountryCode is { } origin) { CheckLength(origin, 3, "Origin country"); Add("ALI+" + E(Required(origin))); }
                if (line.RequestedDeliveryDate is { } requestedDelivery) Date("2", requestedDelivery);
                if (line.Note is not null) Add(FormatNote("AAI", line.Note, envelope.Directory));
                if (line.UnitPrice is null && (line.PriceBaseQuantity is not null || line.PriceBaseUnitCode is not null))
                    throw new FormatException("Price base requires a unit price.");
                if (line.PriceBaseQuantity is null && line.PriceBaseUnitCode is not null) throw new FormatException("Price base unit requires a price base quantity.");
                CheckPriceBase(line.PriceBaseQuantity, line.PriceBaseUnitCode, envelope.Directory);
                if (line.UnitPrice is { } price)
                {
                    var priceSegment = "PRI+AAA:" + price.ToString("0.############################", Inv);
                    if (line.PriceBaseQuantity is { } priceBase)
                    {
                        var baseText = priceBase.ToString("0.############################", Inv); CheckNumericDigits(baseText, 9, "Price base quantity");
                        CheckLength(line.PriceBaseUnitCode, envelope.Directory == EdifactDirectory.D96A ? 3 : 8, "Price base unit");
                        priceSegment += ":::" + baseText + (line.PriceBaseUnitCode is null ? "" : ":" + E(line.PriceBaseUnitCode));
                    }
                    Add(priceSegment);
                }
                WriteAdjustments(line.Adjustments, 99, Add);
            }
            Add("UNS+S"); if (!ean) Add("CNT+2:" + order.Lines.Count.ToString(Inv));
            Add("UNT+" + segments.Count.ToString(Inv) + "+" + E(envelope.MessageReference)); Add("UNZ+1+" + E(envelope.InterchangeReference));
            var provisional = Encoding.Latin1.GetBytes("UNA:+.? '" + string.Join("'", segments) + "'");
            var result = WriteWithEdiNet(Tokenize(provisional).Segments); var replay = Read(result);
            if (!replay.Succeeded) throw new FormatException("Generated order could not be read: " + string.Join("; ", replay.Issues.Select(x => x.Message)));
            if (ean && replay.Envelope != envelope) throw new FormatException("Generated order changed the interchange envelope.");
            var replayOrder = replay.Order!;
            var sourceModel = Project(order); ValidateComparisonInputs(sourceModel);
            var losses = InvoiceConverter.CompareModel(sourceModel, Project(replayOrder));
            // The typed model has no original identifier location; this writer deliberately emits GTIN in LIN.
            losses.AddRange(replay.Losses.Where(x => !ean || !x.Contains("/LIN/C212 (identifier location is not retained)", StringComparison.Ordinal)));
            if (order.ContractReferenceDate != replayOrder.ContractReferenceDate) losses.Add("/order/ContractReferenceDate (not represented in this directory subset)");
            if (order.SellerOrderReferenceDate != replayOrder.SellerOrderReferenceDate) losses.Add("/order/SellerOrderReferenceDate (not represented in this directory subset)");
            if (order.ProjectReferenceDate != replayOrder.ProjectReferenceDate) losses.Add("/order/ProjectReferenceDate (not represented in this directory subset)");
            if (order.PaymentReferenceDate != replayOrder.PaymentReferenceDate) losses.Add("/order/PaymentReferenceDate (not represented in this directory subset)");
            if (order.PaymentInstitution != replayOrder.PaymentInstitution)
                losses.Add("/order/PaymentInstitution (changed during serialization)");
            if (order.PaymentAccountAdditionalName != replayOrder.PaymentAccountAdditionalName)
                losses.Add("/order/PaymentAccountAdditionalName (changed during serialization)");
            if (order.PaymentAccountCurrency != replayOrder.PaymentAccountCurrency)
                losses.Add("/order/PaymentAccountCurrency (changed during serialization)");
            for (var i = 0; i < Math.Min(order.Lines.Count, replayOrder.Lines.Count); i++)
                if (order.Lines[i].RequestedDeliveryDate != replayOrder.Lines[i].RequestedDeliveryDate)
                    losses.Add("/order/Lines[" + i.ToString(Inv) + "]/RequestedDeliveryDate (changed during serialization)");
            if (losses.Count > 0 && !allowLossy) return new(null, losses, [new Issue("edifact", "error", "Generation would discard or change order data.")]);
            return new(result, losses, Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            return new(null, Array.Empty<string>(), [new Issue("edifact", "error", ex.Message)]);
        }
    }

    private static (string? Seller, string? Buyer, string? Standard) ReadEanItems(Cursor cursor, Segment lin, List<string> losses, int index)
    {
        lin.Shape((1, 0), (3, 0), (3, 1));
        string? seller = null, buyer = null, standard = null;
        void Item(Segment segment, int element)
        {
            var id = segment.Optional(element, 0); var qualifier = segment.Optional(element, 1);
            var list = segment.Optional(element, 2); var agency = segment.Optional(element, 3);
            if (id is null && qualifier is null && list is null && agency is null) return;
            if (id is null || qualifier is null) throw new FormatException("Item identifier and qualifier must occur together.");
            CheckLength(id, 35, "Item identifier");
            if (qualifier == "SA" && seller is null) seller = id;
            else if ((qualifier is "IN" or "BP") && buyer is null) buyer = id;
            else if ((qualifier is "SRV" or "EN") && standard is null && IsGtin(id)) standard = id;
            else throw new FormatException("Unsupported or duplicate item identifier.");
            if (list is not null || agency is not null) losses.Add("/Lines/" + index.ToString(Inv) + "/PIA/C212 (identifier list or agency is not represented in the order model)");
            if (segment.Tag == "PIA" && qualifier is ("SRV" or "EN")) losses.Add("/Lines/" + index.ToString(Inv) + "/PIA/C212 (standard identifier location is not retained)");
            if (qualifier is "BP" or "EN") losses.Add("/Lines/" + index.ToString(Inv) + "/" + segment.Tag + "/7143 (identifier qualifier is normalized)");
        }
        Item(lin, 3);
        if (lin.Optional(3, 0) is not null) losses.Add("/Lines/" + index.ToString(Inv) + "/LIN/C212 (identifier location is not retained)");
        var count = 0;
        while (cursor.Is("PIA"))
        {
            if (++count > 25) throw new FormatException("Too many PIA segments.");
            var pia = cursor.Take("PIA");
            pia.Shape((1, 0), (2, 0), (2, 1), (2, 2), (2, 3), (3, 0), (3, 1), (3, 2), (3, 3), (4, 0), (4, 1), (4, 2), (4, 3), (5, 0), (5, 1), (5, 2), (5, 3), (6, 0), (6, 1), (6, 2), (6, 3));
            pia.Expect(1, 0, "1"); _ = pia.Required(2, 0); _ = pia.Required(2, 1);
            for (var element = 2; element <= 6; element++) Item(pia, element);
        }
        return (seller, buyer, standard);
    }

    /// <summary>Checks only the implemented D01B order subset, not complete GS1 or partner rules.</summary>
    public static EdifactEancomValidation ValidateEancom(byte[] data)
    {
        var parsed = Read(data);
        if (!parsed.Succeeded) return new(false, false, parsed.Losses, parsed.Issues);
        if (parsed.Envelope is not { Directory: EdifactDirectory.D01B, AssociationCode: "EAN010" })
            return new(false, false, parsed.Losses, [new Issue("edifact-profile", "error", "D01B ORDERS with EAN010 association is required.")]);
        return new(true, false, parsed.Losses, [new Issue("edifact-profile", "warning", "Complete D01B directory, GS1 EANCOM and partner rules have not been verified.")]);
    }

    private static InvoiceDocument Project(PurchaseOrder order) => new()
    {
        Id = order.Id, IssueDate = order.IssueDate, DeliveryDate = order.DeliveryDate, CurrencyCode = order.CurrencyCode,
        Seller = order.Seller, Buyer = order.Buyer, Delivery = order.Delivery, ContractReference = order.ContractReference, SalesOrderReference = order.SellerOrderReference, ProjectReference = order.ProjectReference, PaymentReference = order.PaymentReference, PaymentTerms = order.PaymentTerms, Payment = order.PaymentMeansCode is null && order.PaymentAccountId is null && order.PaymentInstitutionBic is null ? null : new InvoicePayment(order.PaymentMeansCode, order.PaymentAccountId, order.PaymentInstitutionBic), PaymentAccountName = order.PaymentAccountName, PaymentAccountIsProprietary = order.PaymentAccountId is not null, Note = order.Note, Adjustments = order.Adjustments,
        Lines = order.Lines.Select(x => new InvoiceLine(x.Id, x.Description, x.Quantity, x.UnitCode, x.UnitPrice, null, null, null, Adjustments: x.Adjustments, PriceBaseQuantity: x.PriceBaseQuantity, PriceBaseUnitCode: x.PriceBaseUnitCode, SellerItemId: x.SellerItemId, BuyerItemId: x.BuyerItemId, StandardItemId: x.StandardItemId, StandardItemScheme: x.StandardItemScheme, LineNote: x.Note, OriginCountryCode: x.OriginCountryCode)).ToArray()
    };
}
