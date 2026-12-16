// SIX QR-bill 2.4 payment part and receipt. No banking network or submission credentials.
using System.Text;
using System.Text.Json;
using Codecrete.SwissQRBill.Generator;
using EInvoice.SDK.Invoices;

namespace EInvoice.Countries.Switzerland;

public static class SwissQr
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static Bill FromInvoice(InvoiceDocument invoice, string? creditorHouse = null, string? debtorHouse = null)
    {
        static Address Party(InvoiceParty? party, string? house)
        {
            if (party == null || party.AdditionalStreet != null || party.ThirdAddressLine != null)
                throw new InvalidDataException("Provide one structured street and a separate house number.");
            return new Address
            {
                Name = party.Name, Street = party.Street, HouseNo = house, PostalCode = party.PostalCode,
                Town = party.City, CountryCode = party.CountryCode
            };
        }

        if (invoice.TypeCode != "380" || invoice.Totals?.PayableAmount is not > 0 ||
            invoice.AdditionalPayments.Count > 0 || invoice.PaymentAccountIsProprietary)
            throw new InvalidDataException("A payable invoice with a single IBAN is required.");
        var reference = invoice.PaymentReference?.Replace(" ", "");
        var structured = reference != null && (reference.StartsWith("RF", StringComparison.OrdinalIgnoreCase) ||
            reference.Length == 27 && reference.All(char.IsAsciiDigit));
        return Validate(new Bill
        {
            Account = invoice.Payment?.AccountId,
            Amount = invoice.Totals.PayableAmount,
            Currency = invoice.CurrencyCode,
            Creditor = Party(invoice.Seller, creditorHouse),
            Debtor = Party(invoice.Buyer, debtorHouse),
            Reference = structured ? reference : null,
            UnstructuredMessage = structured ? null : invoice.PaymentReference ?? invoice.Id
        });
    }

    public static Bill Validate(Bill bill)
    {
        if (bill.Currency is not ("CHF" or "EUR") ||
            bill.Currency == "EUR" && bill.ReferenceType == "QRR" ||
            bill.Amount is decimal amount && decimal.Round(amount, 2) != amount ||
            bill.Creditor?.Type != Address.AddressType.Structured ||
            bill.Debtor != null && bill.Debtor.Type != Address.AddressType.Structured)
            throw new InvalidDataException("Invalid SIX 2.4 currency, reference, precision or address.");
        var result = QRBill.Validate(bill);
        if (!result.IsValid || result.HasWarnings) throw new InvalidDataException("Invalid or lossy Swiss payment data.");
        return result.CleanedBill;
    }

    public static Bill Read(string payload)
    {
        if (payload.Length > 4096 || payload.Contains('\0')) throw new InvalidDataException("Invalid QR payload.");
        var lines = payload.Replace("\r\n","\n").Split('\n');
        if (lines.Length is < 31 or > 34 || lines[0] != "SPC" || lines[1] != "0200" || lines[2] != "1" ||
            lines[4] != "S" || lines[20] is not ("S" or "") || lines[30] != "EPD" ||
            lines.Skip(11).Take(7).Any(x => x.Length != 0))
            throw new InvalidDataException("Invalid Swiss payment structure.");
        try { return Validate(QRBill.DecodeQrCodeText(payload)); }
        catch (QRBillValidationException e) { throw new InvalidDataException("Invalid Swiss QR payload.", e); }
    }

    public static string Encode(Bill bill) => QRBill.EncodeQrCodeText(Validate(bill));

    public static byte[] Render(Bill bill, string language = "de")
    {
        var clean = Validate(bill);
        clean.Format = new BillFormat
        {
            GraphicsFormat = GraphicsFormat.PDF, OutputSize = OutputSize.QrBillOnly,
            Language = language switch
            {
                "de" => Language.DE, "fr" => Language.FR, "it" => Language.IT, "rm" => Language.RM,
                "en" => Language.EN, _ => throw new ArgumentException("Unsupported language.")
            }
        };
        return QRBill.Generate(clean);
    }

    public static (byte[] Content, string MediaType) Process(string operation, byte[] input, Func<string,string?> get)
    {
        if (operation is "validate" or "read" or "render")
        {
            var bill = Read(Utf8.GetString(input));
            if (operation == "render") return (Render(bill,get("language") ?? "de"), "application/pdf");
            if (operation == "validate") return ("{\"valid\":true}"u8.ToArray(), "application/json");
            return (JsonSerializer.SerializeToUtf8Bytes(new { bill.Account, bill.Amount, bill.Currency,
                bill.Creditor, bill.Debtor, bill.ReferenceType, bill.Reference, bill.UnstructuredMessage,
                bill.BillInformation, bill.AlternativeSchemes }), "application/json");
        }
        var payment = FromInvoice(InvoiceJson.Read(input).Document, get("creditorHouse"), get("debtorHouse"));
        return operation switch
        {
            "from-json" => (Utf8.GetBytes(Encode(payment)), "text/plain; charset=utf-8"),
            "pdf" => (Render(payment, get("language") ?? "de"), "application/pdf"),
            _ => throw new ArgumentException("Unknown Swiss payment operation.")
        };
    }
}
