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
    public string? SellerOrderReference { get; init; }
    public string? ProjectReference { get; init; }
    public string? PaymentMeansCode { get; init; }
    public string? PaymentReference { get; init; }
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

/// <summary>Read and write the documented bilateral ORDERS subset for D96A and D22A.</summary>
public static class EdifactOrders
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static EdifactOrderReadResult Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var cursor = new Cursor(Tokenize(data));
            var unb = cursor.Take("UNB"); unb.Shape((1, 0), (1, 1), (2, 0), (3, 0), (4, 0), (4, 1), (5, 0));
            unb.Expect(1, 0, "UNOC"); unb.Expect(1, 1, "3");
            var date = unb.Required(4, 0); var time = unb.Required(4, 1);
            if (date.Length != 6 || time.Length != 4 || !int.TryParse(date.AsSpan(0, 2), NumberStyles.None, Inv, out var year) ||
                !DateTime.TryParseExact((year >= 50 ? "19" : "20") + date + time, "yyyyMMddHHmm", Inv, DateTimeStyles.None, out var prepared))
                throw new FormatException("Invalid UNB preparation date or time.");
            var sender = unb.Required(2, 0); var recipient = unb.Required(3, 0); var interchange = unb.Required(5, 0);
            var unh = cursor.Take("UNH"); unh.Shape((1, 0), (2, 0), (2, 1), (2, 2), (2, 3));
            unh.Expect(2, 0, "ORDERS"); unh.Expect(2, 1, "D"); unh.Expect(2, 3, "UN");
            var directory = unh.Required(2, 2) switch { "96A" => EdifactDirectory.D96A, "22A" => EdifactDirectory.D22A, _ => throw new FormatException("Unsupported ORDERS directory.") };
            var message = unh.Required(1, 0); var messageStart = cursor.Position - 1;
            var bgm = cursor.Take("BGM"); bgm.Shape((1, 0), (2, 0), (3, 0)); bgm.Expect(1, 0, "220"); bgm.Expect(3, 0, "9");
            var id = bgm.Required(2, 0); CheckLength(id, directory == EdifactDirectory.D96A ? 35 : 70, "Document identifier"); var issue = ReadDate(cursor.Take("DTM"), "137");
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
            while (cursor.Is("RFF"))
            {
                var rff = cursor.Take("RFF"); rff.Shape((1, 0), (1, 1)); var qualifier = rff.Required(1, 0); CheckLength(rff.Required(1, 1), directory == EdifactDirectory.D96A ? 35 : 70, "Reference identifier");
                if (qualifier is not ("CT" or "VN" or "AEP" or "PQ") || !references.TryAdd(qualifier, rff.Required(1, 1)))
                    throw new FormatException("Unsupported or duplicate order reference.");
            }
            var seller = ReadParty(cursor.Take("NAD"), "SU", directory);
            var bank = cursor.Is("FII") ? ReadBankAccount(cursor.Take("FII"), directory) : EmptyBank;
            seller = ReadPartyDetails(cursor, seller, directory);
            var buyer = ReadParty(cursor.Take("NAD"), "BY", directory);
            buyer = ReadPartyDetails(cursor, buyer, directory);
            var deliveryParty = cursor.IsParty("DP") ? ReadDelivery(cursor, directory) : null;
            var cux = cursor.Take("CUX"); cux.Shape((1, 0), (1, 1), (1, 2)); cux.Expect(1, 0, "2"); cux.Expect(1, 2, "4");
            var currency = cux.Required(1, 1); var adjustments = ReadAdjustments(cursor, directory == EdifactDirectory.D96A ? 15 : 99); var lines = new List<PurchaseOrderLine>();
            while (cursor.Is("LIN"))
            {
                var lin = cursor.Take("LIN"); var lineId = lin.Required(1, 0); CheckLineId(lineId, directory);
                var (sellerItem, buyerItem, standardItem) = ReadItemIdentifiers(cursor, lin, directory);
                var imd = cursor.Take("IMD"); imd.Shape((1, 0), (3, 3)); imd.Expect(1, 0, "F"); var description = imd.Required(3, 3); CheckLength(description, directory == EdifactDirectory.D96A ? 35 : 256, "Item description");
                var qty = cursor.Take("QTY"); qty.Shape((1, 0), (1, 1), (1, 2)); qty.Expect(1, 0, "21");
                var quantity = Number(qty.Required(1, 1), cursor.DecimalMark); var unit = qty.Required(1, 2);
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
                    var pri = cursor.Take("PRI"); pri.Shape((1, 0), (1, 1), (1, 4), (1, 5)); pri.Expect(1, 0, "AAA");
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
            var cnt = cursor.Take("CNT"); cnt.Shape((1, 0), (1, 1)); cnt.Expect(1, 0, "2");
            if (!int.TryParse(cnt.Required(1, 1), NumberStyles.None, Inv, out var lineCount) || lineCount != lines.Count)
                throw new FormatException("CNT line count does not match the order.");
            var unt = cursor.Take("UNT"); unt.Shape((1, 0), (2, 0));
            if (!int.TryParse(unt.Required(1, 0), NumberStyles.None, Inv, out var count) || count != cursor.Position - messageStart)
                throw new FormatException("UNT segment count does not match the message.");
            unt.Expect(2, 0, message); var unz = cursor.Take("UNZ"); unz.Shape((1, 0), (2, 0)); unz.Expect(1, 0, "1"); unz.Expect(2, 0, interchange); cursor.End();
            var order = new PurchaseOrder { Id = id, IssueDate = issue, DeliveryDate = delivery, CurrencyCode = currency, Seller = seller, Buyer = buyer, Delivery = deliveryParty,
                ContractReference = references.GetValueOrDefault("CT"), SellerOrderReference = references.GetValueOrDefault("VN"), ProjectReference = references.GetValueOrDefault("AEP"), PaymentReference = references.GetValueOrDefault("PQ"), PaymentTerms = paymentTerms, PaymentMeansCode = paymentMeans, PaymentAccountId = bank.Account, PaymentAccountName = bank.Name, PaymentAccountAdditionalName = bank.AdditionalName, PaymentAccountCurrency = bank.Currency, PaymentInstitutionBic = bank.Bic, PaymentInstitution = bank.Details, Note = note, Adjustments = adjustments, Lines = lines };
            return new(order, new EdifactEnvelope(sender, recipient, prepared, interchange, message, directory), Array.Empty<string>(), Array.Empty<Issue>());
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
            if (envelope.Directory is not (EdifactDirectory.D96A or EdifactDirectory.D22A)) throw new FormatException("Unsupported ORDERS directory.");
            if (envelope.AssociationCode is not null || envelope.SenderQualifier is not null || envelope.RecipientQualifier is not null || EdifactRaw.HasExtendedEnvelope(envelope)) throw new FormatException("Typed ORDERS generation does not support envelope qualifiers.");
            if (envelope.PreparationTime.Kind != DateTimeKind.Unspecified || envelope.PreparationTime.Year is < 1950 or > 2049 || envelope.PreparationTime.Ticks % TimeSpan.TicksPerMinute != 0)
                throw new FormatException("UNB preparation time must be timezone-free and a whole minute between 1950 and 2049.");
            if (order.Id is null || order.IssueDate is null || order.CurrencyCode is null || order.Seller is null || order.Buyer is null || order.Lines is null || order.Lines.Count == 0)
                throw new FormatException("Order ID, issue date, currency, seller, buyer and lines are required.");
            CheckLength(order.Id, envelope.Directory == EdifactDirectory.D96A ? 35 : 70, "Document identifier");
            var segments = new List<string>(); var size = 9;
            void Add(string segment) { size += segment.Length + 1; if (size > 2_000_000 || segments.Count >= 20_000) throw new FormatException("Interchange exceeds the size limit."); segments.Add(segment); }
            string E(string? value) => Escape(value);
            void Date(string code, DateOnly date) => Add("DTM+" + code + ":" + date.ToString("yyyyMMdd", Inv) + ":102");
            void Reference(string code, string? value) { if (value is not null) { CheckLength(value, envelope.Directory == EdifactDirectory.D96A ? 35 : 70, "Reference identifier"); Add("RFF+" + code + ":" + E(Required(value))); } }
            void Party(string code, InvoiceParty party) => Add(FormatParty(code, party, envelope.Directory));
            Add("UNB+UNOC:3+" + E(Required(envelope.Sender)) + "+" + E(Required(envelope.Recipient)) + "+" + envelope.PreparationTime.ToString("yyMMdd:HHmm", Inv) + "+" + E(Required(envelope.InterchangeReference)));
            Add("UNH+" + E(Required(envelope.MessageReference)) + "+ORDERS:D:" + (envelope.Directory == EdifactDirectory.D96A ? "96A" : "22A") + ":UN");
            Add("BGM+220+" + E(Required(order.Id)) + "+9"); Date("137", order.IssueDate.Value);
            if (order.DeliveryDate is { } delivery) Date("2", delivery);
            if (order.PaymentMeansCode is { } paymentMeans) { CheckLength(paymentMeans, 3, "Payment means code"); Add("PAI+::" + E(Required(paymentMeans))); }
            if (order.Note is not null) Add(FormatNote("AAI", order.Note, envelope.Directory));
            var paymentTerms = order.PaymentTerms;
            if (!string.IsNullOrWhiteSpace(paymentTerms) && paymentTerms.Length <= (envelope.Directory == EdifactDirectory.D96A ? 70 : 512)) Add(FormatNote("PMT", paymentTerms, envelope.Directory));
            Reference("CT", order.ContractReference); Reference("VN", order.SellerOrderReference); Reference("AEP", order.ProjectReference); Reference("PQ", order.PaymentReference);
            Party("SU", order.Seller);
            if (FormatBankAccount(order.PaymentAccountId, order.PaymentAccountName, order.PaymentAccountAdditionalName, order.PaymentAccountCurrency, order.PaymentInstitutionBic, order.PaymentInstitution, envelope.Directory) is { } bank) Add(bank);
            WritePartyDetails(order.Seller, envelope.Directory, Add);
            Party("BY", order.Buyer); WritePartyDetails(order.Buyer, envelope.Directory, Add);
            if (order.Delivery is { } deliveryParty) WriteDelivery(deliveryParty, envelope.Directory, Add);
            Add("CUX+2:" + E(Required(order.CurrencyCode)) + ":4");
            WriteAdjustments(order.Adjustments, envelope.Directory == EdifactDirectory.D96A ? 15 : 99, Add);
            foreach (var line in order.Lines)
            {
                if (line is null || line.Quantity is null) throw new FormatException("Each order line requires ID, description, quantity and unit.");
                var lineId = Required(line.Id); var description = Required(line.Description);
                CheckLineId(lineId, envelope.Directory); CheckLength(description, envelope.Directory == EdifactDirectory.D96A ? 35 : 256, "Item description");
                Add("LIN+" + E(lineId));
                foreach (var itemSegment in FormatItemIdentifiers(line.SellerItemId, line.BuyerItemId, line.StandardItemId, line.StandardItemScheme, envelope.Directory)) Add(itemSegment);
                Add("IMD+F++:::" + E(description));
                Add("QTY+21:" + line.Quantity.Value.ToString("0.############################", Inv) + ":" + E(Required(line.UnitCode)));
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
            Add("UNS+S"); Add("CNT+2:" + order.Lines.Count.ToString(Inv));
            Add("UNT+" + segments.Count.ToString(Inv) + "+" + E(envelope.MessageReference)); Add("UNZ+1+" + E(envelope.InterchangeReference));
            var provisional = Encoding.Latin1.GetBytes("UNA:+.? '" + string.Join("'", segments) + "'");
            var result = WriteWithEdiNet(Tokenize(provisional).Segments); var replay = Read(result);
            if (!replay.Succeeded) throw new FormatException("Generated order could not be read: " + string.Join("; ", replay.Issues.Select(x => x.Message)));
            var replayOrder = replay.Order!;
            var sourceModel = Project(order); ValidateComparisonInputs(sourceModel);
            var losses = InvoiceConverter.CompareModel(sourceModel, Project(replayOrder));
            losses.AddRange(replay.Losses);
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

    private static InvoiceDocument Project(PurchaseOrder order) => new()
    {
        Id = order.Id, IssueDate = order.IssueDate, DeliveryDate = order.DeliveryDate, CurrencyCode = order.CurrencyCode,
        Seller = order.Seller, Buyer = order.Buyer, Delivery = order.Delivery, ContractReference = order.ContractReference, SalesOrderReference = order.SellerOrderReference, ProjectReference = order.ProjectReference, PaymentReference = order.PaymentReference, PaymentTerms = order.PaymentTerms, Payment = order.PaymentMeansCode is null && order.PaymentAccountId is null && order.PaymentInstitutionBic is null ? null : new InvoicePayment(order.PaymentMeansCode, order.PaymentAccountId, order.PaymentInstitutionBic), PaymentAccountName = order.PaymentAccountName, PaymentAccountIsProprietary = order.PaymentAccountId is not null, Note = order.Note, Adjustments = order.Adjustments,
        Lines = order.Lines.Select(x => new InvoiceLine(x.Id, x.Description, x.Quantity, x.UnitCode, x.UnitPrice, null, null, null, Adjustments: x.Adjustments, PriceBaseQuantity: x.PriceBaseQuantity, PriceBaseUnitCode: x.PriceBaseUnitCode, SellerItemId: x.SellerItemId, BuyerItemId: x.BuyerItemId, StandardItemId: x.StandardItemId, StandardItemScheme: x.StandardItemScheme, LineNote: x.Note, OriginCountryCode: x.OriginCountryCode)).ToArray()
    };
}
