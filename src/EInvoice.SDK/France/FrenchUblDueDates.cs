// Maps AFNOR BT-9 to the correct UBL invoice or credit-note location.
using System.Xml.Linq;

namespace EInvoice.SDK.France;

internal static class FrenchUblDueDates
{
    private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    private static readonly XName Invoice = XName.Get("Invoice", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
    private static readonly XName CreditNote = XName.Get("CreditNote", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");

    internal static IEnumerable<XElement> Read(XElement root) => root.Name == Invoice
        ? root.Elements(Cbc + "DueDate")
        : root.Name == CreditNote ? root.Elements(Cac + "PaymentMeans").Elements(Cbc + "PaymentDueDate")
        : throw new InvalidDataException("A UBL invoice or credit note is required.");
}
