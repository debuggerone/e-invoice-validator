// SPDX-License-Identifier: MIT
// Field paths are relative to the document root. Aliases in braces denote syntax variants.
using System.Collections.Frozen;

#if EMBED_INVOICE_GUIDANCE
namespace EInvoice.SDK.InternalGuidance;
internal
#else
namespace EInvoice.Diagnostics;
public
#endif
sealed record RuleGuide(string Rule, string? Term, string? Group, string? Ubl, string? Cii,
    string English, string German, string Fix, string GermanFix, string Source);

#if EMBED_INVOICE_GUIDANCE
internal
#else
public
#endif
static class RuleCatalogue
{
    public const string Edition = "2026-12";
    public static IReadOnlyDictionary<string, RuleGuide> Rules { get; } = Build();

    private static IReadOnlyDictionary<string, RuleGuide> Build()
    {
        const string en = "EN 16931 validation artefacts 1.3.17";
        const string xr = "KoSIT XRechnung 3.0.2 / 2026-08-31";
        const string bis = "Peppol BIS Billing 3.1.0";
        const string agreement = "SupplyChainTradeTransaction/ApplicableHeaderTradeAgreement/";
        const string settlement = "SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/";
        const string ciiTotal = settlement + "SpecifiedTradeSettlementHeaderMonetarySummation/";
        const string ublTotal = "LegalMonetaryTotal/";
        const string seller = "AccountingSupplierParty/Party/";
        const string buyer = "AccountingCustomerParty/Party/";
        const string ciiSeller = agreement + "SellerTradeParty/";
        const string ciiBuyer = agreement + "BuyerTradeParty/";
        const string line = "{InvoiceLine|CreditNoteLine}/";
        const string ciiLine = "SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem/";
        var rules = new Dictionary<string, RuleGuide>(StringComparer.Ordinal);

        void Add(string rule, string? term, string? group, string? ubl, string? cii,
            string explanation, string german, string fix, string germanFix, string source = en) =>
            rules.Add(rule, new(rule, term, group, ubl, cii, explanation, german, fix, germanFix, source));

        void Missing(string id, string? term, string? group, string ubl, string? cii,
            string field, string de, string source = en) =>
            Add(id, term, group, ubl, cii, $"Missing {field}.", $"Pflichtangabe fehlt – {de}.",
                $"Supply the {field} from the original business record at the indicated path.",
                $"Den Wert für „{de}“ aus den Geschäftsdaten am angegebenen Pfad eintragen.", source);

        Missing("BR-01","BT-24","BG-2","CustomizationID","ExchangedDocumentContext/GuidelineSpecifiedDocumentContextParameter/ID","specification identifier","Spezifikationskennung");
        Missing("BR-02","BT-1",null,"ID","ExchangedDocument/ID","invoice number","Rechnungsnummer");
        Missing("BR-03","BT-2",null,"IssueDate","ExchangedDocument/IssueDateTime/DateTimeString","issue date","Rechnungsdatum");
        Missing("BR-04","BT-3",null,"{InvoiceTypeCode|CreditNoteTypeCode}","ExchangedDocument/TypeCode","document type code","Dokumenttypcode");
        Missing("BR-05","BT-5",null,"DocumentCurrencyCode",settlement+"InvoiceCurrencyCode","invoice currency","Rechnungswährung");
        Missing("BR-06","BT-27","BG-4",seller+"PartyLegalEntity/RegistrationName",ciiSeller+"Name","seller legal name","rechtlicher Verkäufername");
        Missing("BR-07","BT-44","BG-7",buyer+"PartyLegalEntity/RegistrationName",ciiBuyer+"Name","buyer legal name","rechtlicher Käufername");
        Missing("BR-08",null,"BG-5",seller+"PostalAddress",ciiSeller+"PostalTradeAddress","seller postal address","Verkäuferanschrift");
        Missing("BR-09","BT-40","BG-5",seller+"PostalAddress/Country/IdentificationCode",ciiSeller+"PostalTradeAddress/CountryID","seller country code","Ländercode des Verkäufers");
        Missing("BR-10",null,"BG-8",buyer+"PostalAddress",ciiBuyer+"PostalTradeAddress","buyer postal address","Käuferanschrift");
        Missing("BR-11","BT-55","BG-8",buyer+"PostalAddress/Country/IdentificationCode",ciiBuyer+"PostalTradeAddress/CountryID","buyer country code","Ländercode des Käufers");
        Missing("BR-12","BT-106","BG-22",ublTotal+"LineExtensionAmount",ciiTotal+"LineTotalAmount","line net total","Summe der Positionsnettos");
        Missing("BR-13","BT-109","BG-22",ublTotal+"TaxExclusiveAmount",ciiTotal+"TaxBasisTotalAmount","total excluding VAT","Nettogesamtbetrag");
        Missing("BR-14","BT-112","BG-22",ublTotal+"TaxInclusiveAmount",ciiTotal+"GrandTotalAmount","total including VAT","Bruttogesamtbetrag");
        Missing("BR-15","BT-115","BG-22",ublTotal+"PayableAmount",ciiTotal+"DuePayableAmount","amount due","Zahlbetrag");
        Missing("BR-16",null,"BG-25","{InvoiceLine|CreditNoteLine}",ciiLine.TrimEnd('/'),"invoice line","Rechnungsposition");
        Missing("BR-21","BT-126","BG-25",line+"ID",ciiLine+"AssociatedDocumentLineDocument/LineID","line identifier","Positionsnummer");
        Missing("BR-22","BT-129","BG-25",line+"{InvoicedQuantity|CreditedQuantity}",ciiLine+"SpecifiedLineTradeDelivery/BilledQuantity","line quantity","Positionsmenge");
        Missing("BR-23","BT-130","BG-25",line+"{InvoicedQuantity|CreditedQuantity}/@unitCode",ciiLine+"SpecifiedLineTradeDelivery/BilledQuantity/@unitCode","unit of measure","Mengeneinheit");
        Missing("BR-24","BT-131","BG-25",line+"LineExtensionAmount",ciiLine+"SpecifiedLineTradeSettlement/SpecifiedTradeSettlementLineMonetarySummation/LineTotalAmount","line net amount","Positionsnetto");
        Missing("BR-25","BT-153","BG-31",line+"Item/Name",ciiLine+"SpecifiedTradeProduct/Name","item name","Artikelbezeichnung");
        Missing("BR-26","BT-146","BG-29",line+"Price/PriceAmount",ciiLine+"SpecifiedLineTradeAgreement/NetPriceProductTradePrice/ChargeAmount","net unit price","Nettopreis");
        Add("BR-27","BT-146","BG-29",rules["BR-26"].Ubl,rules["BR-26"].Cii,
            "The net unit price is negative.","Der Nettopreis ist negativ.",
            "Check the sign and document type with the issuer. Do not silently invert a price.",
            "Vorzeichen und Belegart mit dem Aussteller klären. Den Preis nicht automatisch umkehren.");
        Add("BR-CL-01","BT-3",null,rules["BR-04"].Ubl,rules["BR-04"].Cii,
            "The document type is outside the permitted code list.","Der Dokumenttyp steht nicht in der erlaubten Codeliste.",
            "Choose the UNTDID 1001 code for the actual transaction and profile.",
            "Den zum Geschäftsvorfall und Profil passenden Code aus UNTDID 1001 wählen.");

        Missing("BR-DE-1",null,"BG-16","PaymentMeans",settlement+"SpecifiedTradeSettlementPaymentMeans","payment instructions","Zahlungsanweisungen",xr);
        Missing("BR-DE-2",null,"BG-6",seller+"Contact",ciiSeller+"DefinedTradeContact","seller contact","Verkäuferkontakt",xr);
        Missing("BR-DE-3","BT-37","BG-5",seller+"PostalAddress/CityName",ciiSeller+"PostalTradeAddress/CityName","seller city","Ort des Verkäufers",xr);
        Missing("BR-DE-4","BT-38","BG-5",seller+"PostalAddress/PostalZone",ciiSeller+"PostalTradeAddress/PostcodeCode","seller postal code","PLZ des Verkäufers",xr);
        Missing("BR-DE-5","BT-41","BG-6",seller+"Contact/Name",ciiSeller+"DefinedTradeContact/PersonName","seller contact point","Ansprechpartner des Verkäufers",xr);
        Missing("BR-DE-6","BT-42","BG-6",seller+"Contact/Telephone",ciiSeller+"DefinedTradeContact/TelephoneUniversalCommunication/CompleteNumber","seller telephone number","Telefonnummer des Verkäufers",xr);
        Missing("BR-DE-7","BT-43","BG-6",seller+"Contact/ElectronicMail",ciiSeller+"DefinedTradeContact/EmailURIUniversalCommunication/URIID","seller contact email","Kontakt-E-Mail des Verkäufers",xr);
        Missing("BR-DE-8","BT-52","BG-8",buyer+"PostalAddress/CityName",ciiBuyer+"PostalTradeAddress/CityName","buyer city","Ort des Käufers",xr);
        Missing("BR-DE-9","BT-53","BG-8",buyer+"PostalAddress/PostalZone",ciiBuyer+"PostalTradeAddress/PostcodeCode","buyer postal code","PLZ des Käufers",xr);
        Missing("BR-DE-15","BT-10",null,"BuyerReference",agreement+"BuyerReference","buyer reference","Käuferreferenz",xr);
        Missing("PEPPOL-EN16931-R001","BT-23","BG-2","ProfileID",null,"business process identifier","Prozesskennung",bis);
        Add("PEPPOL-EN16931-R003",null,null,"BuyerReference | OrderReference/ID",null,
            "Neither a buyer reference nor an order reference is present.","Käuferreferenz und Bestellreferenz fehlen.",
            "Use the reference supplied by the buyer or the corresponding purchase order number.",
            "Die vom Käufer mitgeteilte Referenz oder die zugehörige Bestellnummer eintragen.",bis);
        Add("PEPPOL-EN16931-R008",null,null,null,null,"An XML element is empty.","Ein XML-Element ist leer.",
            "Fill required elements. Remove an empty optional element only if permitted.",
            "Pflichtfelder ausfüllen. Leere optionale Elemente nur entfernen, wenn das Profil dies zulässt.",bis);
        Add("PEPPOL-EN16931-R010","BT-49","BG-7",buyer+"EndpointID",null,
            "The buyer's electronic address is missing.","Die elektronische Adresse des Käufers fehlt.",
            "Use the registered buyer endpoint and scheme. A contact email alone is insufficient.",
            "Registrierte Empfängeradresse und Kennungsschema prüfen. Eine Kontakt-E-Mail allein genügt nicht.",bis);
        Add("PEPPOL-EN16931-R020","BT-34","BG-4",seller+"EndpointID",null,
            "The seller's electronic address is missing.","Die elektronische Adresse des Verkäufers fehlt.",
            "Supply the registered seller endpoint and its scheme.","Registrierte Absenderadresse mit Kennungsschema eintragen.",bis);
        Add("PEPPOL-EN16931-R120","BT-131","BG-25",line+"LineExtensionAmount",null,
            "The line amount differs from the calculated net amount.","Der Positionsbetrag weicht vom berechneten Netto ab.",
            "Check quantity × net price / price base quantity + charges − allowances.",
            "Menge × Nettopreis / Preisbasismenge + Zuschläge − Nachlässe prüfen.",bis);

        void Total(int number, int term, string ubl, string cii, string formula) =>
            Add($"BR-CO-{number}", $"BT-{term}", "BG-22", ublTotal+ubl, ciiTotal+cii,
                $"BT-{term} does not reconcile.", $"BT-{term} stimmt rechnerisch nicht.",
                "Reconcile the document values using " + formula, "Belegwerte abgleichen mit " + formula);
        Total(10,106,"LineExtensionAmount","LineTotalAmount","Σ BT-131");
        Total(11,107,"AllowanceTotalAmount","AllowanceTotalAmount","Σ BT-92");
        Total(12,108,"ChargeTotalAmount","ChargeTotalAmount","Σ BT-99");
        Total(13,109,"TaxExclusiveAmount","TaxBasisTotalAmount","BT-106 − BT-107 + BT-108");
        Total(15,112,"TaxInclusiveAmount","GrandTotalAmount","BT-109 + BT-110");
        Total(16,115,"PayableAmount","DuePayableAmount","BT-112 − BT-113 + BT-114");
        Add("BR-CO-14","BT-110","BG-22","TaxTotal/TaxAmount",ciiTotal+"TaxTotalAmount",
            "The invoice VAT total does not reconcile.","Die Umsatzsteuersumme stimmt nicht.",
            "Sum BT-117 in the invoice currency.","BT-117 in Rechnungswährung summieren.");
        return rules.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
