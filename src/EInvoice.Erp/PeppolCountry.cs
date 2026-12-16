// Country routing constraints supplement the host's verified BIS Billing rules.
using System.Xml.Linq;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace EInvoice.Erp;

public abstract class PeppolCountry(string country)
{
    public const string Profile = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0";
    public const string Process = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0";
    public string Country => country;
    public abstract bool SupportsEndpoint(string scheme, string value);
    protected virtual void CheckDomestic(InvoiceParty party, bool seller) { }
    internal virtual void CheckPayments(InvoiceDocument document) { }
    protected static bool Digits(string? value, int length) => value?.Length == length && value.All(char.IsAsciiDigit);
    protected static bool Gln(string value) => Digits(value,13) &&
        value.Select((c,i) => (c-'0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 == 0;

    public string Participant(InvoiceParty party, bool seller)
    {
        if (party.EndpointScheme is not { Length: > 0 } scheme || string.IsNullOrWhiteSpace(party.EndpointId))
            throw new InvalidDataException("Missing electronic address.");
        if (party.CountryCode == Country)
        {
            if (!SupportsEndpoint(scheme,party.EndpointId)) throw new InvalidDataException("Invalid domestic endpoint.");
            CheckDomestic(party,seller);
        }
        return scheme + ":" + party.EndpointId;
    }

    private sealed class Adapter(PeppolCountry rules) : NationalInvoice
    {
        internal InvoiceDocument? CheckedDocument { get; private set; }
        public override string Id => Profile;
        protected override InvoiceDocument Prepare(InvoiceDocument d) => d with
        {
            CustomizationId = Profile, ProcessId = Process,
            Syntax = d.TypeCode == "381" ? InvoiceSyntax.UblCreditNote : InvoiceSyntax.UblInvoice
        };

        protected override XDocument Generate(InvoiceDocument d) => NationalXml.Parse(InvoiceXml.Write(d));
        protected override void Check(XDocument xml)
        {
            var result = InvoiceXml.Read(NationalXml.Serialize(xml));
            if (!result.Succeeded || result.Document is not { } d || d.CustomizationId != Profile || d.ProcessId != Process ||
                d.Syntax is not (InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) ||
                d.Seller == null || d.Buyer == null || d.Seller.CountryCode != rules.Country && d.Buyer.CountryCode != rules.Country)
                throw new InvalidDataException("Expected a matching regional Peppol BIS Billing document.");
            rules.Participant(d.Seller,true);
            rules.Participant(d.Buyer,false);
            rules.CheckPayments(d);
            CheckedDocument = d;
        }
    }

    public async Task<(Result Validation, NationalResult? Output)> ExecuteAsync(string operation, byte[] input,
        Func<byte[],CancellationToken,Task<Result>> validate, bool allowLossy = false, CancellationToken ct = default)
    {
        var adapter = new Adapter(this);
        var writing = operation is "from-json" or "from-xml";
        var converted = writing ? adapter.Convert(operation,input,true) : null;
        var xml = converted?.Content ?? input;
        if (!writing) adapter.ReadNative(xml);
        var verdict = await validate(xml,ct);
        if (this is InternationalBilling market && adapter.CheckedDocument is { } document)
        {
            var local = market.InspectMarket(document).ToArray();
            if (local.Length > 0) verdict = verdict with { Issues = [.. verdict.Issues, .. local] };
        }
        if (!verdict.IsValid || operation == "validate") return (verdict,null);
        var output = converted ?? adapter.Convert(operation,input,allowLossy);
        var losses = output.Losses.ToList();
        if (writing)
        {
            var original = operation == "from-json" ? InvoiceJson.Read(input).Document : InvoiceXml.Read(input).Document!;
            if (original.CustomizationId != null && original.CustomizationId != Profile) losses.Add("CustomizationId");
            if (original.ProcessId != null && original.ProcessId != Process) losses.Add("ProcessId");
        }
        return (verdict,new(allowLossy || losses.Count == 0 ? output.Content : null,losses));
    }
}
