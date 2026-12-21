using System.Text.Json;
using System.Globalization;
using EInvoice.SDK.Persistence;
using EInvoice.SDK.RuleUpdates;
using EInvoice.SDK.France;
using static CliFiles;

internal static class BusinessContextInputs
{
    internal static FrenchBusinessContext15Evidence ReadFrenchBusinessContext(string path, byte[] invoice)
    {
        var bytes = ReadInput(path);
        if (bytes.Length > 1_000_000) throw new InvalidDataException("Business context exceeds its size limit.");
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 5 });
        static Dictionary<string, JsonElement> Fields(JsonElement item, params string[] allowed)
        {
            if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Business context must contain objects.");
            var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in item.EnumerateObject())
                if (!allowed.Contains(property.Name, StringComparer.Ordinal) || !result.TryAdd(property.Name, property.Value))
                    throw new InvalidDataException("Unknown or duplicate business context field.");
            return result;
        }
        static string? OptionalString(Dictionary<string, JsonElement> fields, string name)
        {
            if (!fields.TryGetValue(name, out var item) || item.ValueKind == JsonValueKind.Null) return null;
            if (item.ValueKind != JsonValueKind.String || item.GetString()!.Length > 1024) throw new InvalidDataException("Invalid business context text.");
            return item.GetString();
        }
        static bool? OptionalBool(Dictionary<string, JsonElement> fields, string name)
        {
            if (!fields.TryGetValue(name, out var item) || item.ValueKind == JsonValueKind.Null) return null;
            return item.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new InvalidDataException("Invalid business context flag.") };
        }
        static bool RequiredBool(Dictionary<string, JsonElement> fields, string name) =>
            OptionalBool(fields, name) ?? throw new InvalidDataException("A required business context flag is missing.");
        var fields = Fields(document.RootElement, "validationDate", "invoiceType", "isGoodsSupply", "deliveryAddressDiffers",
            "deliveryAddressLine1", "deliveryCity", "deliveryPostalCode", "deliveryCountry", "depositDateKnownAndDifferent",
            "hasPaymentDueDate", "deliveryDateKnownAndDifferent", "hasDeliveryDateOrPeriod", "lineSellers", "isServiceSupply", "sellerOptedVatOnDebits", "deliveryLineId", "depositPaymentDate", "depositPaymentEvidence", "paidPaymentEvidence", "deliveryAddresses", "deliveryDates", "singleTaxableEntityAssociation");
        if (!DateOnly.TryParseExact(OptionalString(fields, "validationDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new InvalidDataException("Invalid business context date.");
        var lines = new List<FrenchBusinessLineSeller15>();
        if (fields.TryGetValue("lineSellers", out var sellers))
        {
            if (sellers.ValueKind != JsonValueKind.Array || sellers.GetArrayLength() > 10_000)
                throw new InvalidDataException("Invalid business context line sellers.");
            foreach (var item in sellers.EnumerateArray())
            {
                var line = Fields(item, "lineId", "billingProcess", "isGroupWithoutParent", "sellerHasVatNumber", "hasLineVatNumber");
                var lineId = OptionalString(line, "lineId");
                if (string.IsNullOrWhiteSpace(lineId)) throw new InvalidDataException("A group seller line ID is required.");
                lines.Add(new(OptionalString(line, "billingProcess"), RequiredBool(line, "isGroupWithoutParent"),
                    OptionalBool(line, "sellerHasVatNumber"), RequiredBool(line, "hasLineVatNumber")) { LineId = lineId });
            }
        }
        List<FrenchDeliveryAddress15Evidence>? addresses = null;
        if (fields.TryGetValue("deliveryAddresses", out var addressesJson))
        {
            if (addressesJson.ValueKind != JsonValueKind.Array || addressesJson.GetArrayLength() > 10000)
                throw new InvalidDataException("Invalid delivery address evidence.");
            addresses = [];
            foreach (var item in addressesJson.EnumerateArray())
            {
                var address = Fields(item, "inputSha256", "lineId", "occurrence", "addressDiffers", "requiresOwnAddress");
                if (!address.TryGetValue("occurrence", out var occurrence) || occurrence.ValueKind != JsonValueKind.Number || !occurrence.TryGetInt32(out var index))
                    throw new InvalidDataException("Invalid delivery address occurrence.");
                addresses.Add(new(OptionalString(address, "inputSha256") ?? "", OptionalString(address, "lineId"), index, OptionalBool(address, "addressDiffers")) { RequiresOwnAddress = OptionalBool(address, "requiresOwnAddress") });
            }
        }
        FrenchDeliveryDates15Evidence? deliveryDates = null;
        if (fields.TryGetValue("deliveryDates", out var deliveryDatesJson))
        {
            var dateFields = Fields(deliveryDatesJson, "inputSha256", "allDeliveriesProvided", "deliveries", "isPeriodicInvoice", "periodStart", "periodEnd");
            static DateOnly? OptionalDate(Dictionary<string, JsonElement> values, string name)
            {
                var text = OptionalString(values, name);
                if (text is null) return null;
                if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
                    throw new InvalidDataException("Invalid delivery evidence date.");
                return value;
            }
            if (!dateFields.TryGetValue("deliveries", out var deliveriesJson) || deliveriesJson.ValueKind != JsonValueKind.Array || deliveriesJson.GetArrayLength() > 10000)
                throw new InvalidDataException("Invalid delivery date evidence.");
            var deliveryFacts = new List<FrenchActualDelivery15>();
            foreach (var item in deliveriesJson.EnumerateArray())
            {
                var fact = Fields(item, "lineId", "date");
                deliveryFacts.Add(new(OptionalString(fact, "lineId"), OptionalDate(fact, "date") ?? throw new InvalidDataException("Missing delivery date.")));
            }
            deliveryDates = new(OptionalString(dateFields, "inputSha256") ?? "", RequiredBool(dateFields, "allDeliveriesProvided"), deliveryFacts)
            { IsPeriodicInvoice = OptionalBool(dateFields, "isPeriodicInvoice"), PeriodStart = OptionalDate(dateFields, "periodStart"), PeriodEnd = OptionalDate(dateFields, "periodEnd") };
        }
        FrenchDepositPayment15Evidence? depositEvidence = null;
        if (fields.TryGetValue("depositPaymentEvidence", out var depositJson))
        {
            var deposit = Fields(depositJson, "inputSha256", "isDetermined", "paymentDate");
            var dateText = OptionalString(deposit, "paymentDate");
            DateOnly? paymentDate = null;
            if (dateText is not null)
            {
                if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaymentDate))
                    throw new InvalidDataException("Invalid deposit payment evidence date.");
                paymentDate = parsedPaymentDate;
            }
            depositEvidence = new(OptionalString(deposit, "inputSha256") ?? "", OptionalBool(deposit, "isDetermined"), paymentDate);
        }
        FrenchPaidPayment15Evidence? paidEvidence = null;
        if (fields.TryGetValue("paidPaymentEvidence", out var paidJson))
        {
            var paid = Fields(paidJson, "inputSha256", "paymentDate");
            var dateText = OptionalString(paid, "paymentDate");
            DateOnly? paymentDate = null;
            if (dateText is not null)
            {
                if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedPaidDate))
                    throw new InvalidDataException("Invalid paid invoice evidence date.");
                paymentDate = parsedPaidDate;
            }
            paidEvidence = new(OptionalString(paid, "inputSha256") ?? "", paymentDate);
        }
        FrenchSingleTaxableEntity15Association? entityAssociation = null;
        if (fields.TryGetValue("singleTaxableEntityAssociation", out var associationJson))
        {
            var association = Fields(associationJson, "inputSha256", "entitySiren", "representativeVatId", "representsEntity");
            entityAssociation = new(OptionalString(association, "inputSha256") ?? "", OptionalString(association, "entitySiren") ?? "",
                OptionalString(association, "representativeVatId") ?? "", OptionalBool(association, "representsEntity"));
        }
        var hasPaymentDate = OptionalBool(fields, "hasPaymentDueDate") ?? FrenchInvoiceContext15.HasPaymentDueDate(invoice)
            ?? throw new InvalidDataException("The invoice payment date presence could not be established.");
        var hasDeliveryDate = OptionalBool(fields, "hasDeliveryDateOrPeriod") ?? FrenchInvoiceContext15.HasDeliveryDateOrPeriod(invoice)
            ?? throw new InvalidDataException("The invoice delivery date presence could not be established.");
        var depositDateText = OptionalString(fields, "depositPaymentDate");
        DateOnly? depositDate = null;
        if (depositDateText is not null)
        {
            if (!DateOnly.TryParseExact(depositDateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDepositDate))
                throw new InvalidDataException("Invalid advance-payment date.");
            depositDate = parsedDepositDate;
        }
        return new(date, OptionalString(fields, "invoiceType"), OptionalBool(fields, "isGoodsSupply"), OptionalBool(fields, "deliveryAddressDiffers"),
            OptionalString(fields, "deliveryAddressLine1"), OptionalString(fields, "deliveryCity"), OptionalString(fields, "deliveryPostalCode"),
            OptionalString(fields, "deliveryCountry"), OptionalBool(fields, "depositDateKnownAndDifferent"), hasPaymentDate,
            OptionalBool(fields, "deliveryDateKnownAndDifferent"), hasDeliveryDate, lines)
        {
            IsServiceSupply = OptionalBool(fields, "isServiceSupply"),
            SellerOptedVatOnDebits = OptionalBool(fields, "sellerOptedVatOnDebits"),
            DeliveryLineId = OptionalString(fields, "deliveryLineId"),
            DepositPaymentDate = depositDate,
            DepositPaymentEvidence = depositEvidence,
            PaidPaymentEvidence = paidEvidence,
            DeliveryAddresses = addresses,
            DeliveryDates = deliveryDates,
            SingleTaxableEntityAssociation = entityAssociation
        };
    }
}
