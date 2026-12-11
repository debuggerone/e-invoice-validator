using System.Text;
using EInvoice.SDK.Edifact;
using EInvoice.SDK.Invoices;
using EInvoice.Validation;

namespace SmokeCases.Edifact;

internal static class Cases
{
    // Synthetic example, not a trading-partner implementation guideline.
    private const string Invoice = "UNA:+.? 'UNB+UNOC:3+SENDER+RECEIVER+261211:1030+I1'" +
        "UNH+M1+INVOIC:D:22A:UN'BGM+380+INV-1+9'DTM+137:20261211:102'" +
        "RFF+ON:PO?+1'RFF+IV:OLD-1'DTM+171:20261101:102'" +
        "NAD+SU+++Seller+Main Street+Berlin++10115+DE'NAD+BY+++Buyer+++++DE'" +
        "CUX+2:EUR:4'LIN+1'IMD+F++:::Service'QTY+47:2:C62'MOA+203:21'PRI+AAA:10.5'" +
        "TAX+7+VAT+++:::19+S'UNS+S'MOA+79:21'MOA+389:21'MOA+176:3.99'MOA+388:24.99'MOA+9:24.99'" +
        "TAX+7+VAT+++:::19+S'MOA+125:21'MOA+124:3.99'UNT+25+M1'UNZ+1+I1'";
    private static byte[] Bytes(string value) => Encoding.Latin1.GetBytes(value);

    public static int Run(Action<bool, string> check)
    {
        var read = EdifactInvoic.Read(Bytes(Invoice));
        check(read.Succeeded && read.Envelope is { Sender: "SENDER", Recipient: "RECEIVER", MessageReference: "M1", InterchangeReference: "I1" }, "EDIFACT envelope and reference parsing");
        check(read.Document is { Syntax: InvoiceSyntax.EdifactInvoic, TypeCode: "380", PurchaseOrderReference: "PO+1", ReferencedInvoiceId: "OLD-1", Lines: [{ UnitPrice: 10.5m }], TaxSubtotals: [{ TaxAmount: 3.99m }] } parsed && parsed.ReferencedInvoiceDate == new DateOnly(2026, 11, 1), "EDIFACT invoice and reference mapping");
        var generated = EdifactInvoic.Write(read.Document!, read.Envelope!);
        var again = EdifactInvoic.Read(generated.Data!);
        check(generated.Succeeded && generated.Losses.Count == 0 && again.Succeeded && again.Document?.PurchaseOrderReference == "PO+1", "EDIFACT generator escapes and preserves model values");
        var d96Text = Invoice.Replace("INVOIC:D:22A:UN", "INVOIC:D:96A:UN", StringComparison.Ordinal).Replace("MOA+389:21'", "", StringComparison.Ordinal).Replace("MOA+388:24.99'", "", StringComparison.Ordinal).Replace("UNT+25+M1", "UNT+23+M1", StringComparison.Ordinal);
        var d96 = EdifactInvoic.Read(Bytes(d96Text));
        check(d96.Succeeded && d96.Envelope?.Directory == EdifactDirectory.D96A && EdifactInvoic.Write(d96.Document!, d96.Envelope!).Succeeded, "EDIFACT D96A invoice round trip");
        foreach (var fixture in new[] { Invoice, d96Text, d96Text.Replace("INVOIC:D:96A:UN", "INVOIC:D:01B:UN:EAN010", StringComparison.Ordinal) })
        {
            var datedReferences = fixture.Replace("RFF+ON:PO?+1'", "RFF+ON:PO?+1'DTM+171:20261201:102'", StringComparison.Ordinal)
                .Replace("PRI+AAA:10.5'", "PRI+AAA:10.5'RFF+ON:PO?+1:42'DTM+171:20261202:102'", StringComparison.Ordinal)
                .Replace(fixture == Invoice ? "UNT+25+M1" : "UNT+23+M1", fixture == Invoice ? "UNT+28+M1" : "UNT+26+M1", StringComparison.Ordinal);
            var datedRead = EdifactInvoic.Read(Bytes(datedReferences));
            check(datedRead.Succeeded && datedRead.Document?.Lines[0].PurchaseOrderLineId == "42" &&
                datedRead.Losses.Any(x => x.Contains("/RFF[ON]/DTM/171", StringComparison.Ordinal)) &&
                datedRead.Losses.Any(x => x.Contains("/RFF/ON/DTM/171", StringComparison.Ordinal)),
                "INVOIC reports unmapped header and line order reference dates");
            var withNotes = fixture.Replace("DTM+137:20261211:102'", "DTM+137:20261211:102'FTX+AAI+++plain'FTX+AAI+++#AAI#literal'FTX+AAI+++#ZZZ#literal'", StringComparison.Ordinal)
                .Replace(fixture == Invoice ? "UNT+25+M1" : "UNT+23+M1", fixture == Invoice ? "UNT+28+M1" : "UNT+26+M1", StringComparison.Ordinal);
            var noteSource = EdifactInvoic.Read(Bytes(withNotes));
            foreach (var syntax in new[] { InvoiceSyntax.UblInvoice, InvoiceSyntax.CrossIndustryInvoice })
            {
                var noteXml = EdifactConversion.ToXml(Bytes(withNotes), syntax, true);
                var noteEdi = noteXml.Succeeded ? EdifactConversion.FromXml(noteXml.Xml!, noteSource.Envelope!, true) : null;
                var noteAgain = noteEdi?.Succeeded == true ? EdifactInvoic.Read(noteEdi.Data!) : null;
                check(noteAgain?.Document is { Note: "plain", NoteSubjectCode: "AAI", AdditionalNotes: ["#AAI#literal", "#ZZZ#literal"] },
                    "INVOIC and XML preserve qualified note subjects and literal prefix-shaped text");
            }
        }
        var mismatch = EdifactConversion.ToXml(Bytes(Invoice), InvoiceSyntax.UblCreditNote, true);
        check(mismatch.Losses.Any(x => x.StartsWith("/UNB", StringComparison.Ordinal)), "Failed XML conversion still reports the envelope loss");
        var genericInput = Invoice.Replace("LIN+1", "FTX+AAI+++unmapped'LIN+1", StringComparison.Ordinal).Replace("UNT+25+M1", "UNT+26+M1", StringComparison.Ordinal);
        var generic = EdifactRaw.Read(Bytes(genericInput));
        var genericWrite = EdifactRaw.Write(generic.Message!);
        var genericAgain = EdifactRaw.Read(genericWrite.Data!);
        check(generic.Succeeded && genericWrite.Succeeded && genericWrite.Losses.Count == 1 && genericAgain.Message?.Segments.Any(x => x.Tag == "FTX") == true, "EDIFACT generic segment access preserves unmapped values");
        var qualifiedEnvelope = Invoice.Replace("+SENDER+RECEIVER+", "+SENDER:14+RECEIVER:14+", StringComparison.Ordinal)
            .Replace("INVOIC:D:22A:UN'", "INVOIC:D:22A:UN:PROFILE'", StringComparison.Ordinal);
        var qualifiedRaw = EdifactRaw.Read(Bytes(qualifiedEnvelope));
        var qualifiedWrite = qualifiedRaw.Succeeded ? EdifactRaw.Write(qualifiedRaw.Message!) : null;
        var qualifiedAgain = qualifiedWrite?.Succeeded == true ? EdifactRaw.Read(qualifiedWrite.Data!) : null;
        check(qualifiedAgain?.Message?.Segments[0].Elements[1] is ["SENDER", "14"] && qualifiedAgain!.Message!.Segments[1].Elements[1] is ["INVOIC", "D", "22A", "UN", "PROFILE"] &&
            !EdifactInvoic.Read(Bytes(qualifiedEnvelope)).Succeeded, "Raw EDIFACT preserves envelope qualifiers outside the typed agreement");
        check(!EdifactRaw.Read(Bytes(genericInput.Replace("UNT+26+M1", "UNT+26+OTHER", StringComparison.Ordinal))).Succeeded, "EDIFACT generic reader rejects mismatched envelope references");
        foreach (var (messageType, documentType) in new[] { ("INVOIC", "380"), ("INVOIC", "381"), ("ORDERS", "220") })
        {
            // Invented envelope and segments exercise syntax only; this is not a profile example.
            var input = "UNA:+.? 'UNB+UNOC:3+SENDER:14+RECEIVER:14+261211:1030+I1'" +
                "UNH+M1+" + messageType + ":D:01B:UN:EAN010'BGM+" + documentType + "+DOC?+1+9'FTX+AAI+++unmapped'UNT+4+M1'UNZ+1+I1'";
            var ean = EdifactRaw.Read(Bytes(input));
            var output = ean.Succeeded ? EdifactRaw.Write(ean.Message!) : null;
            var reread = output?.Succeeded == true ? EdifactRaw.Read(output.Data!) : null;
            check(ean.Message?.Envelope is { Directory: EdifactDirectory.D01B, AssociationCode: "EAN010" } &&
                reread?.Message is { } roundTrip && roundTrip.Segments[2].Elements[1][0] == "DOC+1" && roundTrip.Segments[3].Elements[3][0] == "unmapped",
                "D01B EAN010 raw invoice, credit note and order retain escaped values and unmapped segments");
            check(!EdifactRaw.Read(Bytes(input.Replace(":UN:EAN010", ":UN:EAN011", StringComparison.Ordinal))).Succeeded &&
                !EdifactRaw.Read(Bytes(input.Replace(":UN:EAN010", ":UN", StringComparison.Ordinal))).Succeeded &&
                !EdifactRaw.Read(Bytes(input.Replace("UNT+4+M1", "UNT+4+OTHER", StringComparison.Ordinal))).Succeeded,
                "D01B raw processing requires the selected association and matching control references");
            check(ean.Message is not null && !EdifactRaw.Write(ean.Message with { Envelope = ean.Message.Envelope with { AssociationCode = "OTHER" } }).Succeeded &&
                (messageType == "INVOIC" ? !EdifactInvoic.Read(Bytes(input)).Succeeded : !EdifactOrders.Read(Bytes(input)).Succeeded),
                "D01B raw metadata cannot silently change identity or enter a bilateral typed mapping");
        }
        check(EdifactProfiles.Supported.Any(x => x.Directory == EdifactDirectory.D01B && x.MessageType == "INVOIC" && x.AssociationCode == "EAN010" && x.PartnerScope == "eancom-2002-s3-invoic-subset-unverified") &&
            EdifactProfiles.Supported.Any(x => x.Directory == EdifactDirectory.D01B && x.MessageType == "ORDERS" && x.PartnerScope == "eancom-2002-s3-orders-subset-unverified"),
            "Profile discovery identifies the bounded D01B invoice and order mappings");
        check(!EdifactInvoic.Write(read.Document!, read.Envelope! with { AssociationCode = "EAN010" }).Succeeded,
            "Bilateral generation refuses to drop an association code");
        var eanInvoice = d96Text.Replace("INVOIC:D:96A:UN'", "INVOIC:D:01B:UN:EAN010'", StringComparison.Ordinal)
            .Replace("+SENDER+RECEIVER+", "+4006381333931:14+4006381333931:14+", StringComparison.Ordinal)
            .Replace("LIN+1'", "LIN+1++4006381333931:SRV'", StringComparison.Ordinal);
        var eanParsed = EdifactInvoic.Read(Bytes(eanInvoice));
        check(eanParsed.Succeeded && eanParsed.Envelope is { Directory: EdifactDirectory.D01B, AssociationCode: "EAN010", SenderQualifier: "14", RecipientQualifier: "14" } &&
            eanParsed.Document?.Lines[0] is { StandardItemId: "4006381333931", StandardItemScheme: "0160" } && eanParsed.Losses.Any(x => x.Contains("/LIN/C212", StringComparison.Ordinal)),
            "EAN010 invoice maps GTINs and reports the lost original identifier location");
        var eanWrite = eanParsed.Succeeded ? EdifactInvoic.Write(eanParsed.Document!, eanParsed.Envelope!) : null;
        var eanAgain = eanWrite?.Succeeded == true ? EdifactInvoic.Read(eanWrite.Data!) : null;
        check(eanAgain?.Document is { } eanAgainDocument && eanAgainDocument.PurchaseOrderReference == "PO+1" && eanAgainDocument.Lines[0].StandardItemId == "4006381333931" && eanAgain?.Envelope?.SenderQualifier == "14",
            "EAN010 generation preserves mapped invoice values and interchange qualifiers");
        var eanValidation = EdifactInvoic.ValidateEancom(Bytes(eanInvoice));
        check(eanValidation.SubsetMatches && !eanValidation.Complete && eanValidation.Losses.Count > 0 && eanValidation.Issues.Any(x => x.Severity == "warning"),
            "EAN010 validation reports subset limits and mapping losses");
        check(!EdifactInvoic.Read(Bytes(eanInvoice.Replace("INVOIC:D:01B:UN:EAN010", "INVOIC:D:01B:UN:EAN011", StringComparison.Ordinal))).Succeeded &&
            !EdifactInvoic.Read(Bytes(eanInvoice.Replace("BGM+380", "BGM+999", StringComparison.Ordinal))).Succeeded &&
            !EdifactInvoic.Read(Bytes(eanInvoice.Replace("4006381333931:14", "4006381333932:14", StringComparison.Ordinal))).Succeeded,
            "EAN010 mapping rejects unselected association codes, unsupported types and invalid GLN checksums");
        var missingDate = eanInvoice.Replace("DTM+137:20261211:102'", "", StringComparison.Ordinal).Replace("UNT+23+M1", "UNT+22+M1", StringComparison.Ordinal);
        check(!EdifactInvoic.Read(Bytes(missingDate)).Succeeded && EdifactInvoic.Read(Bytes(missingDate)).Issues.Any(x => x.Message.Contains("DTM", StringComparison.Ordinal)) &&
            !EdifactInvoic.Write(eanParsed.Document!, eanParsed.Envelope! with { AssociationCode = null }).Succeeded,
            "EAN010 reports missing invoice dates and requires explicit generation identity");
        var eanEnQualifier = EdifactInvoic.Read(Bytes(eanInvoice.Replace("4006381333931:SRV", "4006381333931:EN", StringComparison.Ordinal)));
        check(eanEnQualifier.Succeeded && eanEnQualifier.Losses.Any(x => x.Contains("7143", StringComparison.Ordinal)),
            "EAN010 reports the original EN item qualifier as a conversion loss");
        var eanCredit = EdifactInvoic.Read(Bytes(eanInvoice.Replace("BGM+380", "BGM+381", StringComparison.Ordinal)));
        check(eanCredit.Succeeded && eanCredit.Document?.TypeCode == "381" && EdifactInvoic.Write(eanCredit.Document!, eanCredit.Envelope!).Succeeded,
            "EAN010 credit note maps and generates with explicit directory and association");
        var eanUnknown = eanInvoice.Replace("LIN+1", "ZZZ+unmapped'LIN+1", StringComparison.Ordinal).Replace("UNT+23+M1", "UNT+24+M1", StringComparison.Ordinal);
        check(!EdifactInvoic.Read(Bytes(eanUnknown)).Succeeded && EdifactRaw.Read(Bytes(eanUnknown)).Succeeded,
            "Unsupported EAN010 segments remain available as raw data and are not silently discarded");
        var eanIdsOnly = eanInvoice.Replace("NAD+SU+++Seller+Main Street+Berlin++10115+DE'NAD+BY+++Buyer+++++DE'",
            "NAD+BY+4006381333931::9'NAD+SU+4006381333931::9'", StringComparison.Ordinal);
        var eanIdRead = EdifactInvoic.Read(Bytes(eanIdsOnly));
        check(eanIdRead.Document is { Buyer.PartyGlobalId: "4006381333931", Seller.PartyGlobalId: "4006381333931", Buyer.Name: null } &&
            EdifactInvoic.Write(eanIdRead.Document!, eanIdRead.Envelope!).Succeeded, "EAN010 accepts buyer-first identifier-only parties with validated GLNs");
        var eanXml = eanWrite?.Succeeded == true ? EdifactConversion.ToXml(eanWrite.Data!, InvoiceSyntax.UblInvoice, true) : null;
        var eanFromXml = eanXml?.Succeeded == true ? EdifactConversion.FromXml(eanXml.Xml!, eanParsed.Envelope!, true) : null;
        check(eanXml?.Succeeded == true && eanXml.Losses.Any(x => x.Contains("/UNH", StringComparison.Ordinal)) && eanFromXml?.Succeeded == true,
            "EAN010 conversion to and from UBL reports the lost interchange envelope");
        var eanCii = eanWrite?.Succeeded == true ? EdifactConversion.ToXml(eanWrite.Data!, InvoiceSyntax.CrossIndustryInvoice, true) : null;
        var eanCreditXml = EdifactConversion.ToXml(Bytes(eanInvoice.Replace("BGM+380", "BGM+381", StringComparison.Ordinal)), InvoiceSyntax.UblCreditNote, true);
        check(eanCii?.Succeeded == true && eanCreditXml.Succeeded && !EdifactConversion.ToXml(Bytes(eanInvoice), InvoiceSyntax.UblCreditNote, true).Succeeded,
            "EAN010 supports CII and credit-note XML conversion while rejecting a target type mismatch");
        var unmapped = eanParsed.Document! with { BuyerReference = "not mapped" };
        var eanLoss = EdifactInvoic.Write(unmapped, eanParsed.Envelope!);
        check(!eanLoss.Succeeded && eanLoss.Losses.Any(x => x.Contains("BuyerReference", StringComparison.Ordinal)),
            "EAN010 generation reports unsupported model data and refuses loss by default");
        var eanAllowed = EdifactInvoic.Write(unmapped, eanParsed.Envelope!, true);
        check(eanAllowed.Succeeded && eanAllowed.Losses.Any(x => x.Contains("BuyerReference", StringComparison.Ordinal)),
            "EAN010 permits explicitly requested lossy output and reports the omitted field");
        var eanSparse = eanInvoice.Replace("IMD+F++:::Service'", "", StringComparison.Ordinal)
            .Replace("QTY+47:2:C62'", "QTY+47:2'", StringComparison.Ordinal)
            .Replace("MOA+203:21'", "", StringComparison.Ordinal).Replace("PRI+AAA:10.5'", "", StringComparison.Ordinal)
            .Replace("UNT+23+M1", "UNT+20+M1", StringComparison.Ordinal);
        var sparseRead = EdifactInvoic.Read(Bytes(eanSparse));
        check(sparseRead.Succeeded && sparseRead.Document?.Lines[0] is { Quantity: 2m, Description: null, UnitCode: null, UnitPrice: null, NetAmount: null } &&
            sparseRead.MissingFields.Count == 4 && sparseRead.MissingFields.Any(x => x.EndsWith("/Description", StringComparison.Ordinal)),
            "EAN010 retains GTIN-only line details without inventing descriptions, units, prices or amounts");
        var sparseWrite = sparseRead.Succeeded ? EdifactInvoic.Write(sparseRead.Document!, sparseRead.Envelope!) : null;
        check(sparseWrite?.Succeeded == true && sparseWrite.MissingFields.Count == 4 &&
            EdifactInvoic.ValidateEancom(sparseWrite.Data!).MissingFields.Count == 4,
            "EAN010 generation and subset validation report missing line fields");
        var noQuantity = eanSparse.Replace("QTY+47:2'", "", StringComparison.Ordinal).Replace("UNT+20+M1", "UNT+19+M1", StringComparison.Ordinal);
        var noQuantityRead = EdifactInvoic.Read(Bytes(noQuantity));
        check(noQuantityRead.Succeeded && noQuantityRead.Document?.Lines[0].Quantity is null && noQuantityRead.MissingFields.Contains("/Lines/0/Quantity"),
            "EAN010 reports absent quantity without fabricating a value");
        var orphanUnit = noQuantityRead.Document! with { Lines = [noQuantityRead.Document!.Lines[0] with { UnitCode = "C62" }] };
        var orphanUnitWrite = EdifactInvoic.Write(orphanUnit, noQuantityRead.Envelope!);
        check(!orphanUnitWrite.Succeeded && orphanUnitWrite.Losses.Any(x => x.Contains("UnitCode", StringComparison.Ordinal)),
            "EAN010 reports a unit that cannot be written without its quantity");
        var noHeaderTotals = eanInvoice.Replace("CUX+2:EUR:4'", "", StringComparison.Ordinal).Replace("MOA+9:24.99'", "", StringComparison.Ordinal)
            .Replace("UNT+23+M1", "UNT+21+M1", StringComparison.Ordinal);
        var noTotalsRead = EdifactInvoic.Read(Bytes(noHeaderTotals));
        var noTotalsWrite = noTotalsRead.Succeeded ? EdifactInvoic.Write(noTotalsRead.Document!, noTotalsRead.Envelope!) : null;
        check(noTotalsRead.Succeeded && noTotalsRead.Document?.CurrencyCode is null && noTotalsRead.Document?.Totals?.PayableAmount is null &&
            noTotalsRead.MissingFields.Contains("/CurrencyCode") && noTotalsRead.MissingFields.Contains("/Totals/PayableAmount") && noTotalsWrite?.Succeeded == true,
            "EAN010 reports missing currency and payable amount without inventing values");
        var sparseXml = EdifactConversion.ToXml(Bytes(eanSparse), InvoiceSyntax.UblInvoice, true);
        check(sparseXml.Losses.Any(x => x.Contains("/source/Lines/0/Description", StringComparison.Ordinal)),
            "EAN010 XML conversion reports fields absent from its source even if XML generation fails");
        var reorderedDates = eanInvoice.Replace("DTM+137:20261211:102'", "DTM+35:20261210:102'DTM+137:20261211:102'", StringComparison.Ordinal)
            .Replace("UNT+23+M1", "UNT+24+M1", StringComparison.Ordinal);
        check(EdifactInvoic.Read(Bytes(reorderedDates)).Document is { IssueDate: var issued, DeliveryDate: var delivered } &&
            issued == new DateOnly(2026, 12, 11) && delivered == new DateOnly(2026, 12, 10),
            "EAN010 accepts the invoice date after another header date");
        var datedOrder = eanInvoice.Replace("RFF+ON:PO?+1'", "RFF+ON:PO?+1'DTM+171:20261201:102'", StringComparison.Ordinal)
            .Replace("UNT+23+M1", "UNT+24+M1", StringComparison.Ordinal);
        var datedOrderRead = EdifactInvoic.Read(Bytes(datedOrder));
        check(datedOrderRead.Document?.PurchaseOrderReference == "PO+1" && datedOrderRead.Losses.Any(x => x.Contains("/RFF[ON]/DTM/171", StringComparison.Ordinal)),
            "EAN010 reports a reference date the invoice model cannot preserve");
        var otherLineOrder = eanInvoice.Replace("PRI+AAA:10.5'", "PRI+AAA:10.5'RFF+ON:OTHER:42'", StringComparison.Ordinal)
            .Replace("UNT+23+M1", "UNT+24+M1", StringComparison.Ordinal);
        var otherLineRead = EdifactInvoic.Read(Bytes(otherLineOrder));
        check(otherLineRead.Succeeded && otherLineRead.Document is { PurchaseOrderReference: "PO+1" } otherLineDocument &&
            otherLineDocument.Lines[0].PurchaseOrderLineId is null && otherLineRead.Losses.Any(x => x.Contains("/RFF/ON", StringComparison.Ordinal)),
            "EAN010 reports a line order reference that cannot safely be assigned to the header order");
        var datedLineOrder = eanInvoice.Replace("PRI+AAA:10.5'", "PRI+AAA:10.5'RFF+ON:OTHER'DTM+171:20261201:102'", StringComparison.Ordinal)
            .Replace("UNT+23+M1", "UNT+25+M1", StringComparison.Ordinal);
        var datedLineRead = EdifactInvoic.Read(Bytes(datedLineOrder));
        check(datedLineRead.Succeeded && datedLineRead.Losses.Any(x => x.Contains("/RFF/ON/DTM/171", StringComparison.Ordinal)) &&
            datedLineRead.Losses.Any(x => x.Contains("/RFF/ON (", StringComparison.Ordinal)),
            "EAN010 reports unmapped line-only order references and their dates");
        var serviceEnvelope = eanParsed.Envelope! with
        {
            SenderRoutingAddress = "SEND-ROUTE", RecipientRoutingAddress = "RECV-ROUTE", ApplicationReference = "INVOIC",
            ProcessingPriority = "P", AcknowledgementRequest = "1", CommunicationsAgreement = "AGREEMENT", TestIndicator = "1",
            CommonAccessReference = "COMMON", TransferSequence = "1", TransferIndicator = "F"
        };
        var serviceWrite = EdifactInvoic.Write(eanParsed.Document!, serviceEnvelope);
        var serviceRead = serviceWrite.Succeeded ? EdifactInvoic.Read(serviceWrite.Data!) : null;
        check(serviceRead?.Envelope == serviceEnvelope, "EAN010 preserves supported UNB routing, controls and UNH transfer metadata");
        var extendedRaw = serviceWrite.Succeeded ? EdifactRaw.Read(serviceWrite.Data!) : null;
        var extendedRawWrite = extendedRaw?.Succeeded == true ? EdifactRaw.Write(extendedRaw.Message!) : null;
        check(extendedRawWrite?.Succeeded == true && EdifactRaw.Read(extendedRawWrite.Data!).Message?.Envelope == serviceEnvelope,
            "EAN010 raw round trip retains supported extended service metadata");
        var legacyRaw = extendedRaw?.Message is { } rawMessage ? rawMessage with { Envelope = rawMessage.Envelope with
        {
            SenderRoutingAddress = null, RecipientRoutingAddress = null, ApplicationReference = null, ProcessingPriority = null,
            AcknowledgementRequest = null, CommunicationsAgreement = null, TestIndicator = null, CommonAccessReference = null, TransferSequence = null, TransferIndicator = null
        } } : null;
        check(legacyRaw is not null && EdifactRaw.Write(legacyRaw).Succeeded, "Older raw JSON retains service segments without the newly exposed metadata");
        check(!EdifactInvoic.Write(eanParsed.Document!, serviceEnvelope with { TransferSequence = null }).Succeeded &&
            !EdifactInvoic.Write(eanParsed.Document!, serviceEnvelope with { TestIndicator = "2" }).Succeeded &&
            !EdifactInvoic.Write(eanParsed.Document!, serviceEnvelope with { CommonAccessReference = "" }).Succeeded,
            "EAN010 generation rejects invalid service codes and metadata that cannot be retained");
        var d96NoPrice = d96Text.Replace("PRI+AAA:10.5'", "", StringComparison.Ordinal).Replace("UNT+23+M1", "UNT+22+M1", StringComparison.Ordinal);
        check(!EdifactInvoic.Read(Bytes(d96NoPrice)).Succeeded, "Optional EAN010 price does not relax D96A bilateral requirements");
        var passwordEnvelope = eanInvoice.Replace("261211:1030+I1'", "261211:1030+I1+PASS'", StringComparison.Ordinal);
        var passwordTyped = EdifactInvoic.Read(Bytes(passwordEnvelope));
        check(!passwordTyped.Succeeded && passwordTyped.Issues.All(x => !x.Message.Contains("PASS", StringComparison.Ordinal)) && EdifactRaw.Read(Bytes(passwordEnvelope)).Succeeded,
            "EAN010 keeps unsupported password composites raw-only without echoing their contents in errors");
        var addressed = read.Document! with { Seller = read.Document!.Seller! with { AdditionalStreet = "Floor 2", ThirdAddressLine = "Rear", Region = "Berlin" } };
        var addressWrite = EdifactInvoic.Write(addressed, read.Envelope!);
        var addressRead = EdifactInvoic.Read(addressWrite.Data!);
        check(addressWrite.Succeeded && addressRead.Document?.Seller is { AdditionalStreet: "Floor 2", ThirdAddressLine: "Rear", Region: "Berlin" }, "D22A retains structured street lines and subdivision name");
        var d96Region = d96.Document! with { Seller = d96.Document!.Seller! with { Region = "Berlin" } };
        var d96RegionWrite = EdifactInvoic.Write(d96Region, d96.Envelope!);
        check(!d96RegionWrite.Succeeded && d96RegionWrite.Losses.Any(x => x.Contains("/Region", StringComparison.Ordinal)), "D96A reports ambiguous subdivision name mapping");
        var d96Address = d96.Document! with { Seller = d96.Document!.Seller! with { AdditionalStreet = "Floor 2", ThirdAddressLine = "Rear" } };
        var d96AddressWrite = EdifactInvoic.Write(d96Address, d96.Envelope!);
        check(d96AddressWrite.Succeeded && EdifactInvoic.Read(d96AddressWrite.Data!).Document?.Seller is { AdditionalStreet: "Floor 2", ThirdAddressLine: "Rear" }, "D96A preserves additional street lines");
        check(!EdifactInvoic.Read(Bytes(d96Text.Replace("Main Street+Berlin++10115", "Main Street+Berlin+BE+10115", StringComparison.Ordinal))).Succeeded,
            "D96A rejects an unmapped subdivision identifier");
        var nonnumericLine = d96.Document! with { Lines = [d96.Document!.Lines[0] with { Id = "A1" }] };
        check(!EdifactInvoic.Write(nonnumericLine, d96.Envelope!).Succeeded, "D96A requires numeric line identifiers");
        check(!EdifactInvoic.Write(read.Document!, read.Envelope! with { Directory = EdifactDirectory.Unspecified }).Succeeded, "EDIFACT generation requires an explicit directory version");
        var d96Loss = EdifactInvoic.Write(read.Document!, read.Envelope! with { Directory = EdifactDirectory.D96A });
        check(!d96Loss.Succeeded && d96Loss.Losses.Any(x => x.Contains("TaxExclusiveAmount", StringComparison.Ordinal)), "D96A generation reports unsupported invoice totals");
        var d96Credit = EdifactInvoic.Read(Bytes(d96Text.Replace("BGM+380", "BGM+381", StringComparison.Ordinal)));
        check(d96Credit.Succeeded && EdifactInvoic.Write(d96Credit.Document!, d96Credit.Envelope!).Succeeded, "EDIFACT D96A credit note round trip");
        foreach (var fixture in new[] { Invoice, d96Text })
        {
            var originalCount = fixture == Invoice ? "UNT+25+M1" : "UNT+23+M1";
            var nextCount = fixture == Invoice ? "UNT+26+M1" : "UNT+24+M1";
            var itemText = fixture.Replace("LIN+1'", "LIN+1++SELL?+1:SA'PIA+1+BUY-1:BP'", StringComparison.Ordinal).Replace(originalCount, nextCount, StringComparison.Ordinal);
            var itemRead = EdifactInvoic.Read(Bytes(itemText));
            var itemWrite = itemRead.Succeeded ? EdifactInvoic.Write(itemRead.Document!, itemRead.Envelope!) : null;
            check(itemRead.Document?.Lines[0] is { SellerItemId: "SELL+1", BuyerItemId: "BUY-1" } && itemWrite?.Succeeded == true &&
                EdifactInvoic.Read(itemWrite!.Data!).Document?.Lines[0] is { SellerItemId: "SELL+1", BuyerItemId: "BUY-1" }, "INVOIC preserves buyer and supplier item identifiers");
            check(!EdifactInvoic.Read(Bytes(itemText.Replace("BUY-1:BP", "BUY-1:SA", StringComparison.Ordinal))).Succeeded &&
                !EdifactInvoic.Read(Bytes(itemText.Replace("BUY-1:BP", "BUY-1:ZZZ", StringComparison.Ordinal))).Succeeded,
                "INVOIC rejects duplicate and unsupported item identifiers");
            var referencedText = fixture.Replace("PRI+AAA:10.5'", "PRI+AAA:10.5'RFF+ON:PO?+1:42'", StringComparison.Ordinal).Replace(originalCount, nextCount, StringComparison.Ordinal);
            var referencedRead = EdifactInvoic.Read(Bytes(referencedText));
            var referencedWrite = referencedRead.Succeeded ? EdifactInvoic.Write(referencedRead.Document!, referencedRead.Envelope!) : null;
            check(referencedRead.Document?.Lines[0].PurchaseOrderLineId == "42" && referencedWrite?.Succeeded == true &&
                EdifactInvoic.Read(referencedWrite!.Data!).Document?.Lines[0].PurchaseOrderLineId == "42", "INVOIC purchase order line reference round trip");
            check(!EdifactInvoic.Read(Bytes(referencedText.Replace("RFF+ON:PO?+1:42", "RFF+ON:OTHER:42", StringComparison.Ordinal))).Succeeded,
                "INVOIC rejects a line order reference that differs from the header");
            var periodSource = EdifactInvoic.Read(Bytes(fixture));
            var partiesDocument = periodSource.Document! with
            {
                Seller = periodSource.Document!.Seller! with { VatId = "VAT+1", TaxRegistrationId = "FISCAL-1", TaxRegistrationScheme = "FC", ContactName = "Seller contact", ContactTelephone = "+123", ContactEmail = "seller@example.invalid" },
                Buyer = periodSource.Document!.Buyer! with { VatId = "VAT-2", ContactEmail = "buyer@example.invalid" },
                Delivery = new InvoiceDelivery("Ship-to", "9876543210123", "0088", new InvoicePostalAddress("Main+1", "Floor 2", null, "Berlin", "10115", null, "DE"))
            };
            var partiesWrite = EdifactInvoic.Write(partiesDocument, periodSource.Envelope!);
            var partiesRead = partiesWrite.Succeeded ? EdifactInvoic.Read(partiesWrite.Data!) : null;
            check(partiesRead?.Document is { Seller: { VatId: "VAT+1", TaxRegistrationId: "FISCAL-1", TaxRegistrationScheme: "FC", ContactName: "Seller contact", ContactTelephone: "+123", ContactEmail: "seller@example.invalid" }, Buyer: { VatId: "VAT-2", ContactEmail: "buyer@example.invalid" }, Delivery: { Name: "Ship-to", LocationId: "9876543210123", LocationScheme: "0088", Address: { Street: "Main+1", AdditionalStreet: "Floor 2", CountryCode: "DE" } } },
                "INVOIC preserves tax references, contacts and the delivery party");
            var idOnlyDelivery = periodSource.Document! with { Delivery = new InvoiceDelivery(null, "DEST-1", null, null) };
            var idOnlyWrite = EdifactInvoic.Write(idOnlyDelivery, periodSource.Envelope!);
            check(idOnlyWrite.Succeeded && EdifactInvoic.Read(idOnlyWrite.Data!).Document?.Delivery is { Name: null, LocationId: "DEST-1", Address: null }, "INVOIC preserves an identifier-only delivery party");
            var partyIdentifier = fixture.Replace("CUX+2:EUR:4", "NAD+DP+PARTY-1++Ship-to'CUX+2:EUR:4", StringComparison.Ordinal).Replace(originalCount, nextCount, StringComparison.Ordinal);
            check(!EdifactInvoic.Read(Bytes(partyIdentifier)).Succeeded && EdifactRaw.Read(Bytes(partyIdentifier)).Succeeded, "INVOIC does not confuse a delivery party identifier with a location identifier");
            if (partiesWrite.Succeeded)
            {
                var unsupportedContact = Encoding.Latin1.GetString(partiesWrite.Data!).Replace(":TE'", ":FX'", StringComparison.Ordinal);
                check(!EdifactInvoic.Read(Bytes(unsupportedContact)).Succeeded, "INVOIC rejects an unmapped contact channel");
            }
            var longContact = partiesDocument with { Seller = partiesDocument.Seller! with { ContactName = new string('x', periodSource.Envelope!.Directory == EdifactDirectory.D96A ? 36 : 257) } };
            var longContactWrite = EdifactInvoic.Write(longContact, periodSource.Envelope!);
            check(!longContactWrite.Succeeded && longContactWrite.Losses.Any(x => x.Contains("ContactName", StringComparison.Ordinal)), "INVOIC reports contact names beyond directory limits");
            var gtinDocument = periodSource.Document! with { Lines = [periodSource.Document!.Lines[0] with { StandardItemId = "1234567890128", StandardItemScheme = "0160", OriginCountryCode = "DE" }] };
            var gtinWrite = EdifactInvoic.Write(gtinDocument, periodSource.Envelope!);
            var gtinRead = gtinWrite.Succeeded ? EdifactInvoic.Read(gtinWrite.Data!) : null;
            check(gtinRead?.Document?.Lines[0] is { StandardItemId: "1234567890128", StandardItemScheme: "0160", OriginCountryCode: "DE" }, "INVOIC maps a valid EAN/GTIN and country of origin in both directories");
            var extraOrigin = fixture.Replace("QTY+47:2:C62'", "QTY+47:2:C62'ALI+DE+EXTRA'", StringComparison.Ordinal).Replace(originalCount, nextCount, StringComparison.Ordinal);
            check(!EdifactInvoic.Read(Bytes(extraOrigin)).Succeeded, "INVOIC rejects unmapped ALI conditions rather than dropping them");
            var badGtin = gtinDocument with { Lines = [gtinDocument.Lines[0] with { StandardItemId = "1234567890129" }] };
            var badGtinWrite = EdifactInvoic.Write(badGtin, periodSource.Envelope!);
            check(!badGtinWrite.Succeeded && badGtinWrite.Losses.Any(x => x.Contains("StandardItem", StringComparison.Ordinal)) &&
                !EdifactInvoic.Read(Bytes(fixture.Replace("LIN+1'", "LIN+1++1234567890129:EN'", StringComparison.Ordinal))).Succeeded,
                "INVOIC reports an invalid GTIN and rejects a bad check digit on input");
            var gtin14 = gtinDocument with { Lines = [gtinDocument.Lines[0] with { StandardItemId = "01234567890128" }] };
            var gtin14Write = EdifactInvoic.Write(gtin14, periodSource.Envelope!);
            check(periodSource.Envelope!.Directory == EdifactDirectory.D22A ? gtin14Write.Succeeded : !gtin14Write.Succeeded && gtin14Write.Losses.Count > 0,
                "INVOIC reports D96A GTIN representations that are not mapped");
            var enriched = periodSource.Document! with
            {
                Payment = new InvoicePayment("30", null, null), PaymentReference = "PAY+1", PaymentTerms = "Pay within 30 days", ReceivingAdviceReference = "REC-1",
                Adjustments = [new InvoiceAdjustment(false, 2m, 20m, 10m, "42", "Service+allowance", "S", 19m, "VAT")],
                Totals = periodSource.Document!.Totals! with { AllowanceTotalAmount = 2m, ChargeTotalAmount = 1m },
                Lines = [periodSource.Document!.Lines[0] with { Adjustments = [new InvoiceAdjustment(true, 1m, 20m, 5m, "AAA", "Service:charge", null, null, null)] }]
            };
            var enrichedWrite = EdifactInvoic.Write(enriched, periodSource.Envelope!);
            var enrichedRead = enrichedWrite.Succeeded ? EdifactInvoic.Read(enrichedWrite.Data!) : null;
            check(enrichedRead?.Document is { Payment.MeansCode: "30", PaymentReference: "PAY+1", PaymentTerms: "Pay within 30 days", ReceivingAdviceReference: "REC-1", Adjustments: [{ IsCharge: false, Amount: 2m, BaseAmount: 20m, Percent: 10m, ReasonCode: "42", Reason: "Service+allowance", TaxSchemeCode: "VAT" }], Totals.AllowanceTotalAmount: 2m, Totals.ChargeTotalAmount: 1m, Lines: [{ Adjustments: [{ IsCharge: true, Amount: 1m, ReasonCode: "AAA", Reason: "Service:charge" }] }] },
                "INVOIC maps payment instructions, references and header and line adjustments");
            var unsupported = enriched with { Payment = enriched.Payment! with { FinancialInstitutionId = "SYNTHETIC" }, Adjustments = [enriched.Adjustments[0] with { Reason = new string('x', 36) }] };
            var lossResult = EdifactInvoic.Write(unsupported, periodSource.Envelope!);
            var lossyResult = EdifactInvoic.Write(unsupported, periodSource.Envelope!, true);
            check(!lossResult.Succeeded && lossResult.Losses.Any(x => x.Contains("FinancialInstitutionId", StringComparison.Ordinal)) && lossResult.Losses.Any(x => x.Contains("/Reason", StringComparison.Ordinal)) && lossyResult.Succeeded,
                "INVOIC reports unsupported institution identification and excessive adjustment text");
            var bankDocument = enriched with { Payment = new InvoicePayment("30", "ACCOUNT+1", "TESTDE01XXX"), PaymentAccountName = "Holder:1", PaymentAccountIsProprietary = true };
            var bankRefused = EdifactInvoic.Write(bankDocument, periodSource.Envelope!);
            var bankWrite = EdifactInvoic.Write(bankDocument, periodSource.Envelope!, true);
            var bankRead = bankWrite.Succeeded ? EdifactInvoic.Read(bankWrite.Data!) : null;
            check(!bankRefused.Succeeded && bankRefused.Losses.Any(x => x.Contains("scheme", StringComparison.Ordinal)) && bankRead?.Document is { Payment: { AccountId: "ACCOUNT+1", FinancialInstitutionId: "TESTDE01XXX" }, PaymentAccountName: "Holder:1", PaymentAccountIsProprietary: true } && bankRead!.Losses.Any(x => x.Contains("scheme", StringComparison.Ordinal)),
                "INVOIC preserves the account and BIC and reports the account's unspecified scheme");
            if (bankWrite.Succeeded)
            {
                var xmlBank = EdifactConversion.ToXml(bankWrite.Data!, InvoiceSyntax.CrossIndustryInvoice, true);
                var parsedBank = xmlBank.Succeeded ? InvoiceXml.Read(xmlBank.Xml!) : null;
                check(xmlBank.Losses.Any(x => x.Contains("scheme", StringComparison.Ordinal)) && parsedBank?.Document is { Payment: { AccountId: "ACCOUNT+1", FinancialInstitutionId: "TESTDE01XXX" }, PaymentAccountIsProprietary: true },
                    "INVOIC to CII retains the account and reports missing scheme information");
                var ublBank = EdifactConversion.ToXml(bankWrite.Data!, InvoiceSyntax.UblInvoice, true);
                var parsedUblBank = ublBank.Succeeded ? InvoiceXml.Read(ublBank.Xml!) : null;
                check(ublBank.Succeeded && ublBank.Losses.Any(x => x.Contains("proprietary-account", StringComparison.Ordinal)) &&
                    parsedUblBank?.Document?.Payment?.AccountId == "ACCOUNT+1" && !EdifactConversion.ToXml(bankWrite.Data!, InvoiceSyntax.UblInvoice).Succeeded,
                    "INVOIC to UBL reports the lost account distinction and allows explicit lossy conversion");
            }
            var bicOnly = enriched with { Payment = new InvoicePayment("30", null, "TESTDE01") };
            var bicOnlyWrite = EdifactInvoic.Write(bicOnly, periodSource.Envelope!);
            check(bicOnlyWrite.Succeeded && EdifactInvoic.Read(bicOnlyWrite.Data!).Document?.Payment?.FinancialInstitutionId == "TESTDE01", "INVOIC maps an eight-character BIC without an account");
            var invalidBic = enriched with { Payment = new InvoicePayment("30", null, "NOT-A-BIC") };
            var invalidBicWrite = EdifactInvoic.Write(invalidBic, periodSource.Envelope!);
            check(!invalidBicWrite.Succeeded && invalidBicWrite.Losses.Any(x => x.Contains("FinancialInstitutionId", StringComparison.Ordinal)), "INVOIC reports unsupported institution identifiers");
            var ibanDocument = bankDocument with { PaymentAccountIsProprietary = false };
            var ibanLoss = EdifactInvoic.Write(ibanDocument, periodSource.Envelope!);
            check(!ibanLoss.Succeeded && ibanLoss.Losses.Any(x => x.Contains("PaymentAccountIsProprietary", StringComparison.Ordinal)), "INVOIC reports loss of an explicitly identified account scheme");
            var otherPayee = bankDocument with { Payee = new InvoicePayee("Other", "9876543210123", "0088", null, null) };
            var payeeLoss = EdifactInvoic.Write(otherPayee, periodSource.Envelope!);
            var payeeWrite = EdifactInvoic.Write(otherPayee, periodSource.Envelope!, true);
            var payeeRead = payeeWrite.Succeeded ? EdifactInvoic.Read(payeeWrite.Data!) : null;
            check(!payeeLoss.Succeeded && payeeRead?.Document is { Payee: { Name: "Other", Id: "9876543210123", IdScheme: "0088" }, Payment: { AccountId: "ACCOUNT+1", FinancialInstitutionId: "TESTDE01XXX" } }, "INVOIC attaches the receiving account to a separate payee");
            var bankText = fixture.Replace("NAD+BY", "FII+RB+ACCOUNT?+1:Holder'" + "NAD+BY", StringComparison.Ordinal).Replace(originalCount, nextCount, StringComparison.Ordinal);
            var unknownBank = bankText.Replace("Holder'", "Holder+UNKNOWN'", StringComparison.Ordinal);
            var unknownRead = EdifactInvoic.Read(Bytes(unknownBank));
            check(!EdifactInvoic.Read(Bytes(bankText.Replace("FII+RB", "FII+BF", StringComparison.Ordinal))).Succeeded &&
                unknownRead.Succeeded && unknownRead.Losses.Any(x => x.Contains("C088", StringComparison.Ordinal)) && unknownRead.Document?.Payment?.FinancialInstitutionId is null,
                "INVOIC rejects unsupported party qualifiers and reports unknown institution codes");
            var conflictingPayee = bankText.Replace("CUX+2:EUR:4", "NAD+PE+++Other'CUX+2:EUR:4", StringComparison.Ordinal)
                .Replace(nextCount, fixture == Invoice ? "UNT+27+M1" : "UNT+25+M1", StringComparison.Ordinal);
            check(!EdifactInvoic.Read(Bytes(conflictingPayee)).Succeeded, "INVOIC rejects a seller bank when a distinct payee is present");
            var invalidSwift = EdifactInvoic.Read(Bytes(bankText.Replace("Holder'", "Holder+TESTDE0?+::17'", StringComparison.Ordinal)));
            check(invalidSwift.Succeeded && invalidSwift.Losses.Any(x => x.Contains("C088", StringComparison.Ordinal)) && invalidSwift.Document?.Payment?.FinancialInstitutionId is null,
                "INVOIC reports a malformed S.W.I.F.T. identifier");
            var bankDetails = bankText.Replace("Holder'", "Holder+BANK-1:25:131:BRANCH-1:::Bank:City+DE'", StringComparison.Ordinal);
            var bankDetailsRead = EdifactInvoic.Read(Bytes(bankDetails));
            check(bankDetailsRead.Succeeded && bankDetailsRead.Losses.Any(x => x.Contains("C088", StringComparison.Ordinal)) && EdifactRaw.Read(Bytes(bankDetails)).Succeeded,
                "INVOIC reports institution and branch data that its invoice model cannot retain");
            var accountExtras = EdifactInvoic.Read(Bytes(bankText.Replace("Holder'", "Holder:Additional:EUR'", StringComparison.Ordinal)));
            check(accountExtras.Succeeded && accountExtras.Losses.Any(x => x.Contains("additional holder name", StringComparison.Ordinal)), "INVOIC reports additional account fields omitted by the invoice model");
            if (periodSource.Envelope!.Directory == EdifactDirectory.D96A)
            {
                var qualified = EdifactInvoic.Read(Bytes(bankText.Replace("Holder'", "Holder+TESTDE01:25:17'", StringComparison.Ordinal)));
                check(qualified.Document?.Payment?.FinancialInstitutionId == "TESTDE01" && qualified.Losses.Any(x => x.Contains("1131", StringComparison.Ordinal)),
                    "D96A retains a SWIFT bank identifier and reports its extra code-list qualifier");
            }
            check(EdifactRaw.Read(Bytes(unknownBank)).Message?.Segments.Any(x => x.Tag == "FII" && x.Elements.Count >= 3 && x.Elements[2][0] == "UNKNOWN") == true,
                "Raw EDIFACT retains unsupported institution details");
            var longReason = enriched with { Adjustments = [enriched.Adjustments[0] with { ReasonCode = "TOO-LONG" }] };
            var longReasonWrite = EdifactInvoic.Write(longReason, periodSource.Envelope!);
            check(!longReasonWrite.Succeeded && longReasonWrite.Losses.Any(x => x.Contains("ReasonCode", StringComparison.Ordinal)), "INVOIC reports an adjustment code that cannot fit the directory");
            var longTerms = enriched with { PaymentTerms = new string('T', periodSource.Envelope!.Directory == EdifactDirectory.D96A ? 71 : 513) };
            var longTermsWrite = EdifactInvoic.Write(longTerms, periodSource.Envelope!);
            check(!longTermsWrite.Succeeded && longTermsWrite.Losses.Any(x => x.Contains("PaymentTerms", StringComparison.Ordinal)), "INVOIC reports payment terms exceeding the directory limit");
            var pmtNote = enriched with { Note = "Other payment information", NoteSubjectCode = "PMT" };
            var pmtWrite = EdifactInvoic.Write(pmtNote, periodSource.Envelope!);
            check(!pmtWrite.Succeeded && pmtWrite.Losses.Any(x => x.Contains("/Note", StringComparison.Ordinal)), "INVOIC reports a note that conflicts with payment terms");
            var noCode = enriched with { Adjustments = [enriched.Adjustments[0] with { ReasonCode = null, Reason = new string('x', 35) }, enriched.Adjustments[0] with { IsCharge = true, ReasonCode = null, Reason = "Charge+text" }] };
            var noCodeWrite = EdifactInvoic.Write(noCode, periodSource.Envelope!);
            var noCodeRead = noCodeWrite.Succeeded ? EdifactInvoic.Read(noCodeWrite.Data!) : null;
            check(noCodeRead?.Document?.Adjustments is [{ ReasonCode: null, Reason.Length: 35 }, { IsCharge: true, ReasonCode: null, Reason: "Charge+text" }], "INVOIC preserves uncoded adjustment descriptions and the 35-character boundary");
            if (enrichedWrite.Succeeded)
            {
                var wrongPercentage = Encoding.Latin1.GetString(enrichedWrite.Data!).Replace("PCD+1:10", "PCD+2:10", StringComparison.Ordinal);
                check(!EdifactInvoic.Read(Bytes(wrongPercentage)).Succeeded, "INVOIC rejects an adjustment percentage with a conflicting qualifier");
                var wrongReason = Encoding.Latin1.GetString(enrichedWrite.Data!).Replace("ALC+A+:42", "ALC+C+:42", StringComparison.Ordinal);
                check(!EdifactInvoic.Read(Bytes(wrongReason)).Succeeded, "INVOIC rejects a charge using the allowance reason code position");
                foreach (var target in new[] { InvoiceSyntax.UblInvoice, InvoiceSyntax.CrossIndustryInvoice })
                {
                    var converted = EdifactConversion.ToXml(enrichedWrite.Data!, target, true);
                    var xmlRead = converted.Succeeded ? InvoiceXml.Read(converted.Xml!) : null;
                    check(xmlRead?.Document is { Payment.MeansCode: "30", PaymentReference: "PAY+1", Adjustments: [{ Amount: 2m }], Lines: [{ Adjustments: [{ Amount: 1m }] }] },
                        "INVOIC converts mapped payment and adjustments to invoice XML");
                }
            }
            var enrichedCredit = EdifactInvoic.Write(enriched with { TypeCode = "381" }, periodSource.Envelope!);
            check(enrichedCredit.Succeeded && EdifactInvoic.Read(enrichedCredit.Data!).Document is { TypeCode: "381", Adjustments: [{ Amount: 2m }] },
                "Credit notes retain allowance and payment data");
            var periodDocument = periodSource.Document! with { ProjectReference = "PROJECT+1", PeriodStart = new DateOnly(2026, 11, 1), PeriodEnd = new DateOnly(2026, 11, 30),
                Lines = [periodSource.Document!.Lines[0] with { PeriodStart = new DateOnly(2026, 11, 2), PeriodEnd = new DateOnly(2026, 11, 29) }] };
            var periodWrite = EdifactInvoic.Write(periodDocument, periodSource.Envelope!);
            var periodRead = periodWrite.Succeeded ? EdifactInvoic.Read(periodWrite.Data!) : null;
            check(periodRead?.Document is { ProjectReference: "PROJECT+1", PeriodStart: not null, PeriodEnd: not null, Lines: [{ PeriodStart: not null, PeriodEnd: not null }] } p &&
                p.PeriodStart == new DateOnly(2026, 11, 1) && p.Lines[0].PeriodEnd == new DateOnly(2026, 11, 29), "INVOIC retains header and line period dates");
            var duplicatePeriod = fixture.Replace("QTY+47:2:C62'", "QTY+47:2:C62'DTM+194:20261101:102'DTM+194:20261102:102'", StringComparison.Ordinal)
                .Replace(originalCount, fixture == Invoice ? "UNT+27+M1" : "UNT+25+M1", StringComparison.Ordinal);
            check(!EdifactInvoic.Read(Bytes(duplicatePeriod)).Succeeded, "INVOIC rejects duplicate line period qualifiers");
            var priced = EdifactInvoic.Read(Bytes(fixture.Replace("PRI+AAA:10.5", "PRI+AAA:10.5:::100:C62", StringComparison.Ordinal)));
            check(priced.Succeeded && priced.Document?.Lines[0] is { PriceBaseQuantity: 100m, PriceBaseUnitCode: "C62" } &&
                EdifactInvoic.Write(priced.Document!, priced.Envelope!).Succeeded, "INVOIC price basis survives parsing and generation");
            check(!EdifactInvoic.Read(Bytes(fixture.Replace("PRI+AAA:10.5", "PRI+AAA:10.5:::0:C62", StringComparison.Ordinal))).Succeeded &&
                !EdifactInvoic.Read(Bytes(fixture.Replace("PRI+AAA:10.5", "PRI+AAA:10.5::::C62", StringComparison.Ordinal))).Succeeded,
                "INVOIC rejects zero and missing price bases");
        }
        check(!EdifactInvoic.Read(Bytes(d96Text.Replace("PRI+AAA:10.5", "PRI+AAA:10.5:::1:LONG", StringComparison.Ordinal))).Succeeded,
            "D96A rejects an overlong price basis unit");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("MOA+389:21", "MOA+125:21", StringComparison.Ordinal))).Succeeded, "EDIFACT rejects taxable amount as invoice net total");
        var credit = EdifactInvoic.Read(Bytes(Invoice.Replace("BGM+380", "BGM+381", StringComparison.Ordinal)));
        var creditWrite = EdifactInvoic.Write(credit.Document!, credit.Envelope!);
        check(credit.Succeeded && credit.Document?.TypeCode == "381" && creditWrite.Succeeded && EdifactInvoic.Read(creditWrite.Data!).Document?.TypeCode == "381", "EDIFACT credit note round trip");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("UNT+25+M1", "UNT+24+M1", StringComparison.Ordinal))).Succeeded, "EDIFACT rejects incorrect message count");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("UNT+25+M1", "UNT+25+M2", StringComparison.Ordinal))).Succeeded && !EdifactInvoic.Read(Bytes(Invoice.Replace("UNZ+1+I1", "UNZ+1+I2", StringComparison.Ordinal))).Succeeded, "EDIFACT rejects mismatched control references");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("INVOIC:D:22A:UN", "INVOIC:D:99A:UN", StringComparison.Ordinal))).Succeeded && !EdifactInvoic.Read(Bytes(Invoice + Invoice)).Succeeded, "EDIFACT rejects unknown directory and multiple interchanges");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("RFF+ON:PO?+1", "RFF+ON:PO?x1", StringComparison.Ordinal))).Succeeded && !EdifactInvoic.Read(Bytes(Invoice[..^1])).Succeeded, "EDIFACT rejects invalid release and truncation");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("RFF+ON:PO?+1", "RFF+ON:PO?+1:EXTRA", StringComparison.Ordinal))).Succeeded, "EDIFACT rejects unsupported reference components");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("LIN+1", "FTX+AAI+++unmapped'LIN+1", StringComparison.Ordinal))).Succeeded, "EDIFACT rejects unsupported segments");
        check(!EdifactInvoic.Read(Bytes(Invoice.Replace("10.5", "0.12345678901234567890123456789", StringComparison.Ordinal))).Succeeded, "EDIFACT rejects overprecision");
        var comma = Invoice.Replace("UNA:+.? '", "UNA:+,? '", StringComparison.Ordinal).Replace("10.5", "10,5", StringComparison.Ordinal).Replace("3.99", "3,99", StringComparison.Ordinal).Replace("24.99", "24,99", StringComparison.Ordinal);
        check(EdifactInvoic.Read(Bytes(comma)).Document?.Lines[0].UnitPrice == 10.5m, "EDIFACT honors UNA decimal mark");
        var alternative = Invoice.Replace("?", "~", StringComparison.Ordinal).Replace(":", "^", StringComparison.Ordinal).Replace("+", "*", StringComparison.Ordinal).Replace("'", "!", StringComparison.Ordinal).Replace("PO~*1", "PO+1", StringComparison.Ordinal);
        check(EdifactInvoic.Read(Bytes(alternative)).Document?.PurchaseOrderReference == "PO+1", "EDIFACT honors custom UNA delimiters and escapes");
        var rawAlternative = EdifactRaw.Read(Bytes(alternative));
        var rawAlternativeWrite = EdifactRaw.Write(rawAlternative.Message!);
        check(rawAlternative.Succeeded && rawAlternativeWrite.Succeeded && EdifactRaw.Read(rawAlternativeWrite.Data!).Message?.Separators == rawAlternative.Message?.Separators, "EDIFACT generic writer retains custom service characters");
        var noted = read.Document! with { Note = "Header note", NoteSubjectCode = "AAI", Lines = [read.Document!.Lines[0] with { LineNote = "Line note" }] };
        var notedWrite = EdifactInvoic.Write(noted, read.Envelope!);
        var notedRead = EdifactInvoic.Read(notedWrite.Data!);
        check(notedWrite.Succeeded && notedRead.Document is { Note: "Header note", NoteSubjectCode: "AAI", Lines: [{ LineNote: "Line note" }] }, "EDIFACT invoice notes round trip");
        var longNote = d96.Document! with { Note = new string('x', 71), NoteSubjectCode = "AAI" };
        check(!EdifactInvoic.Write(longNote, d96.Envelope!).Succeeded, "D96A rejects note text exceeding its directory component limit");
        var references = read.Document! with { AdditionalInvoiceReferences = [new("OLD-2", new DateOnly(2026, 10, 1))] };
        var referenceWrite = EdifactInvoic.Write(references, read.Envelope!);
        var referenceRead = EdifactInvoic.Read(referenceWrite.Data!);
        check(referenceWrite.Succeeded && referenceRead.Document?.AdditionalInvoiceReferences is [{ Id: "OLD-2", IssueDate: not null }], "EDIFACT preserves multiple preceding invoice references");
        var dispatch = EdifactInvoic.Write(read.Document! with { DespatchAdviceReference = "D+1" }, read.Envelope!);
        check(dispatch.Succeeded && EdifactInvoic.Read(dispatch.Data!).Document?.DespatchAdviceReference == "D+1", "EDIFACT dispatch references retain their qualifier and escaped value");
        var withNote = read.Document! with { Note = "unmapped" };
        var refused = EdifactInvoic.Write(withNote, read.Envelope!);
        var allowed = EdifactInvoic.Write(withNote, read.Envelope!, allowLossy: true);
        check(!refused.Succeeded && refused.Losses.Any(x => x.Contains("/Note", StringComparison.Ordinal)) && allowed.Succeeded && allowed.Losses.Count > 0, "EDIFACT generation reports and gates loss");
        check(!EdifactInvoic.Write(read.Document! with { IssueDate = null }, read.Envelope!).Succeeded, "EDIFACT generation rejects missing required data");
        check(!EdifactInvoic.Write(read.Document!, read.Envelope! with { MessageReference = "x\nUNZ+1" }).Succeeded, "EDIFACT envelope rejects control characters");
        check(!EdifactInvoic.Write(read.Document!, read.Envelope! with { PreparationTime = DateTime.SpecifyKind(read.Envelope!.PreparationTime, DateTimeKind.Utc) }).Succeeded, "EDIFACT rejects timestamps whose timezone would be lost");
        var xmlResult = EdifactConversion.ToXml(Bytes(Invoice), InvoiceSyntax.UblInvoice, allowLossy: true);
        check(xmlResult.Succeeded && xmlResult.Losses.Any(x => x.Contains("/UNB", StringComparison.Ordinal)) &&
            !EdifactConversion.ToXml(Bytes(Invoice), InvoiceSyntax.UblInvoice).Succeeded, "EDIFACT XML conversion reports envelope loss");
        var back = EdifactConversion.FromXml(xmlResult.Xml!, read.Envelope!, allowLossy: true);
        check(back.Succeeded && EdifactInvoic.Read(back.Data!).Document?.Id == "INV-1", "EDIFACT XML bridge maps invoice data");
        check(!EdifactConversion.ToXml(Bytes(Invoice), InvoiceSyntax.UblCreditNote, true).Succeeded, "EDIFACT conversion rejects invoice and credit-note mismatch");
        check(!EdifactInvoic.Read(new byte[2_000_001]).Succeeded, "EDIFACT input limit");
        var order = new PurchaseOrder { Id = "PO-1", IssueDate = new DateOnly(2026, 12, 11), CurrencyCode = "EUR", Seller = new("Seller", PartyGlobalId: "1234567890123", PartyGlobalScheme: "0088"), Buyer = new("Buyer", PartyLocalId: "BUY-1"), ContractReference = "CT+1", ProjectReference = "PROJECT+1", Note = "Order note", Lines = [new("1", "Item", 2m, "C62", 10m, "Line note")] };
        foreach (var version in new[] { EdifactDirectory.D96A, EdifactDirectory.D22A })
        {
            var orderWrite = EdifactOrders.Write(order, read.Envelope! with { Directory = version });
            var orderRead = EdifactOrders.Read(orderWrite.Data!);
            check(orderWrite.Succeeded && orderRead.Succeeded && orderRead.Envelope?.Directory == version && orderRead.Order is { Id: "PO-1", ContractReference: "CT+1", ProjectReference: "PROJECT+1", Seller.PartyGlobalScheme: "0088", Buyer.PartyLocalId: "BUY-1", Note: "Order note", Lines: [{ Quantity: 2m, UnitPrice: 10m, Note: "Line note" }] }, "EDIFACT ORDERS version and mapping");
            var basedOrder = order with { Lines = [order.Lines[0] with { PriceBaseQuantity = 100m, PriceBaseUnitCode = "C62" }] };
            var basedWrite = EdifactOrders.Write(basedOrder, read.Envelope! with { Directory = version });
            check(basedWrite.Succeeded && EdifactOrders.Read(basedWrite.Data!).Order?.Lines[0] is { PriceBaseQuantity: 100m, PriceBaseUnitCode: "C62" }, "ORDERS price basis round trip");
            check(!EdifactOrders.Write(basedOrder with { Lines = [basedOrder.Lines[0] with { PriceBaseQuantity = 0m }] }, read.Envelope! with { Directory = version }).Succeeded &&
                !EdifactOrders.Write(basedOrder with { Lines = [basedOrder.Lines[0] with { UnitPrice = null }] }, read.Envelope! with { Directory = version }).Succeeded,
                "ORDERS rejects invalid price bases");
            var identifiedOrder = order with { Delivery = new InvoiceDelivery("Ship-to", "DEST-1", null, new InvoicePostalAddress("Main+1", null, null, "Berlin", "10115", null, "DE")), Lines = [order.Lines[0] with { SellerItemId = "SELL+1", BuyerItemId = "BUY-1", StandardItemId = "1234567890128", StandardItemScheme = "0160", OriginCountryCode = "DE", RequestedDeliveryDate = new DateOnly(2026, 12, 20) }] };
            var identifiedWrite = EdifactOrders.Write(identifiedOrder, read.Envelope! with { Directory = version });
            var identifiedRead = identifiedWrite.Succeeded ? EdifactOrders.Read(identifiedWrite.Data!) : null;
            check(identifiedRead?.Order?.Lines[0] is { SellerItemId: "SELL+1", BuyerItemId: "BUY-1", StandardItemId: "1234567890128", StandardItemScheme: "0160", OriginCountryCode: "DE", RequestedDeliveryDate: not null } line && line.RequestedDeliveryDate == new DateOnly(2026, 12, 20),
                "EDIFACT ORDERS preserves item identifiers and requested delivery date");
            check(identifiedRead?.Order?.Delivery is { Name: "Ship-to", LocationId: "DEST-1", Address.Street: "Main+1" }, "EDIFACT ORDERS retains the delivery party and address");
            var adjustedOrder = order with { Seller = order.Seller! with { VatId = "VAT+1", ContactName = "Seller contact", ContactEmail = "seller@example.invalid" }, PaymentMeansCode = "30", PaymentReference = "PAY+1", PaymentTerms = "Pay within 30 days", PaymentAccountId = "ACCOUNT+1", PaymentAccountName = "Holder:1", PaymentInstitutionBic = "TESTDE01XXX", Adjustments = [new InvoiceAdjustment(false, 2m, 20m, 10m, "42", "Service+allowance", null, null, null)],
                Lines = [order.Lines[0] with { Adjustments = [new InvoiceAdjustment(true, 1m, null, null, "AAA", "Service:charge", null, null, null)] }] };
            var adjustedWrite = EdifactOrders.Write(adjustedOrder, read.Envelope! with { Directory = version });
            var adjustedRead = adjustedWrite.Succeeded ? EdifactOrders.Read(adjustedWrite.Data!) : null;
            check(adjustedRead?.Order is { Seller: { VatId: "VAT+1", ContactName: "Seller contact", ContactEmail: "seller@example.invalid" }, PaymentMeansCode: "30", PaymentReference: "PAY+1", PaymentTerms: "Pay within 30 days", PaymentAccountId: "ACCOUNT+1", PaymentAccountName: "Holder:1", PaymentInstitutionBic: "TESTDE01XXX", Adjustments: [{ IsCharge: false, Amount: 2m, ReasonCode: "42", Reason: "Service+allowance" }], Lines: [{ Adjustments: [{ IsCharge: true, Amount: 1m, ReasonCode: "AAA", Reason: "Service:charge" }] }] }, "ORDERS maps party, payment account, terms and adjustment descriptions");
            var unknownOrder = adjustedWrite.Succeeded ? Encoding.Latin1.GetString(adjustedWrite.Data!).Replace("TESTDE01XXX::17", "TESTDE01XXX::5", StringComparison.Ordinal) : "";
            var unknownOrderRead = EdifactOrders.Read(Bytes(unknownOrder));
            check(unknownOrderRead.Succeeded && unknownOrderRead.Losses.Count == 0 && unknownOrderRead.Order is { PaymentInstitutionBic: null, PaymentInstitution: { Identifier: "TESTDE01XXX", Agency: "5" } },
                "ORDERS retains an institution code with a different agency without treating it as a BIC");
            var institution = new EdifactInstitution("BANK-1", "25", "131", "BRANCH-1", null, null, "Example Bank", "Example City", "DE");
            var genericOrder = adjustedOrder with { PaymentAccountAdditionalName = "Additional holder", PaymentAccountCurrency = "EUR", PaymentInstitutionBic = null, PaymentInstitution = institution };
            var genericWriteOrder = EdifactOrders.Write(genericOrder, read.Envelope! with { Directory = version });
            var genericRead = genericWriteOrder.Succeeded ? EdifactOrders.Read(genericWriteOrder.Data!) : null;
            check(genericRead is { Order: { PaymentAccountAdditionalName: "Additional holder", PaymentAccountCurrency: "EUR" } parsedInstitution, Losses.Count: 0 } && parsedInstitution.PaymentInstitution == institution, "ORDERS preserves account, non-BIC institution and branch details");
            if (genericWriteOrder.Succeeded)
            {
                var genericAgainOrder = EdifactOrders.Write(genericRead!.Order!, genericRead!.Envelope!);
                check(genericAgainOrder.Succeeded && EdifactOrders.Read(genericAgainOrder.Data!).Order?.PaymentInstitution == institution, "ORDERS regenerates retained institution qualifiers");
            }
            var conflictingInstitution = adjustedOrder with { PaymentInstitution = institution };
            var conflictWrite = EdifactOrders.Write(conflictingInstitution, read.Envelope! with { Directory = version });
            check(!conflictWrite.Succeeded && conflictWrite.Losses.Any(x => x.Contains("FinancialInstitutionId", StringComparison.Ordinal)), "ORDERS reports a BIC conflicting with the retained institution scheme");
            var missingInstitution = genericOrder with { PaymentInstitution = institution with { Identifier = null } };
            check(!EdifactOrders.Write(missingInstitution, read.Envelope! with { Directory = version }).Succeeded, "ORDERS rejects institution qualifiers without their identifier");
            var invalidOrder = adjustedOrder with { PaymentInstitutionBic = "NOT-A-BIC" };
            var invalidOrderWrite = EdifactOrders.Write(invalidOrder, read.Envelope! with { Directory = version });
            check(!invalidOrderWrite.Succeeded && invalidOrderWrite.Losses.Any(x => x.Contains("FinancialInstitutionId", StringComparison.Ordinal)), "ORDERS reports an unmappable institution identifier");
            var oversizedOrder = adjustedOrder with { PaymentAccountId = new string('A', 36), Adjustments = [adjustedOrder.Adjustments[0] with { Reason = new string('x', 36) }] };
            var oversizedWrite = EdifactOrders.Write(oversizedOrder, read.Envelope! with { Directory = version });
            check(!oversizedWrite.Succeeded && oversizedWrite.Losses.Any(x => x.Contains("Payment", StringComparison.Ordinal)) && oversizedWrite.Losses.Any(x => x.Contains("Reason", StringComparison.Ordinal)),
                "ORDERS reports account identifiers and adjustment descriptions exceeding directory limits");
            var altered = Encoding.Latin1.GetString(orderWrite.Data!).Replace("CNT+2:1", "CNT+2:2", StringComparison.Ordinal);
            check(!EdifactOrders.Read(Bytes(altered)).Succeeded, "EDIFACT ORDERS rejects incorrect line count");
        }
        // Synthetic bounded example; it is not the GS1 guide's complete textile message.
        var eanOrder = "UNA:+.? 'UNB+UNOC:3+4006381333931:14:ROUTE+4006381333931:14+261211:1030+I1++APP++++1'" +
            "UNH+M1+ORDERS:D:01B:UN:EAN010+COMMON+1:F'BGM+220:::FM200+PO-1+9'DTM+137:20261211:102'" +
            "RFF+CT:CONTRACT'DTM+171:20261201:102'NAD+SU+4006381333931::9'NAD+BY+4006381333931::9'" +
            "CUX+2:EUR:9'LIN+1++4006381333931:SRV'PIA+1+SELL:SA::91+BUY:IN::92'QTY+21:20'PRI+AAA:10::LIU'UNS+S'UNT+14+M1'UNZ+1+I1'";
        var eanOrderRead = EdifactOrders.Read(Bytes(eanOrder));
        check(eanOrderRead.Succeeded && eanOrderRead.Envelope is { AssociationCode: "EAN010", SenderRoutingAddress: "ROUTE", CommonAccessReference: "COMMON", TransferSequence: "1", TransferIndicator: "F", TestIndicator: "1" } &&
            eanOrderRead.Order is { ContractReference: "CONTRACT", ContractReferenceDate: not null, CurrencyCode: "EUR", Lines: [{ StandardItemId: "4006381333931", SellerItemId: "SELL", BuyerItemId: "BUY", Quantity: 20m, UnitCode: null, Description: null }] } &&
            eanOrderRead.Losses.Any(x => x.Contains("/BGM/", StringComparison.Ordinal)) && eanOrderRead.Losses.Any(x => x.Contains("/LIN/", StringComparison.Ordinal)) && eanOrderRead.Losses.Any(x => x.Contains("/PIA/", StringComparison.Ordinal)) && eanOrderRead.Losses.Any(x => x.Contains("/PRI/", StringComparison.Ordinal)),
            "D01B orders map sparse GS1 values, reference dates and service metadata with explicit source losses");
        var eanOrderWrite = eanOrderRead.Succeeded ? EdifactOrders.Write(eanOrderRead.Order!, eanOrderRead.Envelope!) : null;
        var eanOrderAgain = eanOrderWrite?.Succeeded == true ? EdifactOrders.Read(eanOrderWrite.Data!) : null;
        check(eanOrderAgain?.Envelope == eanOrderRead.Envelope && eanOrderAgain?.Order?.ContractReferenceDate == new DateOnly(2026, 12, 1) && eanOrderAgain?.Order?.Lines[0].BuyerItemId == "BUY" &&
            EdifactOrders.ValidateEancom(Bytes(eanOrder)).SubsetMatches && !EdifactOrders.ValidateEancom(Bytes(eanOrder)).Complete,
            "D01B order generation retains reference dates and envelope and reports incomplete validation");
        check(!EdifactOrders.Read(Bytes(eanOrder.Replace("EAN010", "EAN011", StringComparison.Ordinal))).Succeeded &&
            !EdifactOrders.Read(Bytes(eanOrder.Replace("UNT+14+M1", "UNT+13+M1", StringComparison.Ordinal))).Succeeded &&
            !EdifactOrders.Read(Bytes(eanOrder.Replace("LIN+1++4006381333931:SRV", "LIN+1++4006381333932:SRV", StringComparison.Ordinal))).Succeeded &&
            !EdifactOrders.Read(Bytes(eanOrder.Replace("UNS+S", "ZZZ+UNKNOWN'UNS+S", StringComparison.Ordinal).Replace("UNT+14+M1", "UNT+15+M1", StringComparison.Ordinal))).Succeeded &&
            !EdifactOrders.Read(new byte[2_000_001]).Succeeded,
            "D01B orders reject wrong association, controls, GTINs, unsupported segments and oversized input");
        var eanWithCount = eanOrder.Replace("UNS+S'", "UNS+S'CNT+2:1'", StringComparison.Ordinal).Replace("UNT+14+M1", "UNT+15+M1", StringComparison.Ordinal);
        check(EdifactOrders.Read(Bytes(eanWithCount)).Losses.Any(x => x.Contains("/CNT/2", StringComparison.Ordinal)) &&
            !EdifactOrders.Read(Bytes(eanWithCount.Replace("CNT+2:1", "CNT+2:2", StringComparison.Ordinal))).Succeeded,
            "D01B order count is checked and its unretained source presence is reported");
        if (eanOrderRead.Succeeded)
        {
            var eanLossOrder = eanOrderRead.Order! with { Seller = eanOrderRead.Order!.Seller! with { TradingName = "not mapped" } };
            check(!EdifactOrders.Write(eanLossOrder, eanOrderRead.Envelope!).Succeeded && EdifactOrders.Write(eanLossOrder, eanOrderRead.Envelope!, true).Losses.Any(x => x.Contains("TradingName", StringComparison.Ordinal)) &&
                !EdifactOrders.Write(eanOrderRead.Order!, eanOrderRead.Envelope! with { AssociationCode = null }).Succeeded,
                "D01B order generation requires explicit identity and gates model losses");
            var bilateralDate = order with { ContractReferenceDate = new DateOnly(2026, 12, 1) };
            check(EdifactOrders.Write(bilateralDate, read.Envelope!).Losses.Any(x => x.Contains("ContractReferenceDate", StringComparison.Ordinal)), "Bilateral order generation reports unsupported reference dates");
        }
        var extraParty = order with { Seller = order.Seller! with { TradingName = "unmapped" } };
        var orderLoss = EdifactOrders.Write(extraParty, read.Envelope!);
        var orderAllowed = EdifactOrders.Write(extraParty, read.Envelope!, true);
        check(!orderLoss.Succeeded && orderLoss.Losses.Any(x => x.Contains("/TradingName", StringComparison.Ordinal)) && orderAllowed.Succeeded, "EDIFACT ORDERS reports losses");
        check(!EdifactOrders.Write(order, read.Envelope! with { AssociationCode = "EAN010" }).Succeeded,
            "Bilateral order generation refuses to drop an association code");
        var rulesCount = DirectoryCases.Run(check);
        var d22Path = Environment.GetEnvironmentVariable("EINVOICE_TEST_EDIFACT_D22A_ARCHIVE");
        if (d22Path is not null)
        {
            var rules = EdifactDirectoryRules.Load(d22Path, EdifactDirectory.D22A);
            var wrongVersionRejected = false;
            try { _ = EdifactDirectoryRules.Load(d22Path, EdifactDirectory.D96A); }
            catch (InvalidDataException) { wrongVersionRejected = true; }
            check(wrongVersionRejected, "Directory loader rejects an archive under the wrong version hash");
            var directoryResult = rules.Validate(Bytes(Invoice));
            check(directoryResult.StructureMatches && !directoryResult.Complete && !directoryResult.Issues.Any(x => x.Severity == "error"), "Pinned D22A directory accepts the supported example without claiming full validation");
            var listPath = Path.Combine(Path.GetTempPath(), "einvoice-edifact-list-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var listBytes = Encoding.UTF8.GetBytes("{\"directory\":\"D22A\",\"elementId\":\"6345\",\"codes\":[\"USD\"]}");
                File.WriteAllBytes(listPath, listBytes);
                var list = EdifactExternalCodeList.Load(listPath, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(listBytes)));
                var checkedList = rules.Validate(Bytes(Invoice), [list]);
                check(checkedList.Issues.Any(x => x.Severity == "error" && x.Message.Contains("6345", StringComparison.Ordinal)), "Directory validation applies the configured currency list to the actual message");
                check(rules.Validate(Bytes(Invoice), [list, list]).Issues.Any(x => x.Severity == "error" && x.Message.Contains("identities", StringComparison.Ordinal)), "Directory validation rejects duplicate list identities");
                if (Environment.GetEnvironmentVariable("EINVOICE_TEST_EDIFACT_D96A_ARCHIVE") is { } otherPath)
                    check(EdifactDirectoryRules.Load(otherPath, EdifactDirectory.D96A).Validate(Bytes(Invoice), [list]).Issues.Any(x => x.Severity == "error" && x.Message.Contains("identities", StringComparison.Ordinal)), "Directory validation rejects lists for another release");
            }
            finally { File.Delete(listPath); }
            var extended = read.Document! with { Seller = read.Document!.Seller! with { VatId = "VAT-1", TaxRegistrationId = "FISCAL-1", TaxRegistrationScheme = "FC", ContactName = "Contact", ContactEmail = "test@example.invalid" }, PaymentTerms = "Pay within 30 days", Payment = new InvoicePayment("30", "ACCOUNT-1", "TESTDE01"), PaymentAccountName = "Holder", PaymentAccountIsProprietary = true, PeriodStart = new DateOnly(2026, 11, 1), Adjustments = [new InvoiceAdjustment(false, 2m, 20m, 10m, "42", "Service", "S", 19m, "VAT")], Lines = [read.Document!.Lines[0] with { SellerItemId = "SELL-1", BuyerItemId = "BUY-1", StandardItemId = "1234567890128", StandardItemScheme = "0160", PurchaseOrderLineId = "1", PeriodEnd = new DateOnly(2026, 11, 30), Adjustments = [new InvoiceAdjustment(true, 1m, null, null, "AAA", "Charge", null, null, null)] }] };
            var extendedWrite = EdifactInvoic.Write(extended, read.Envelope!, true);
            var extendedCheck = extendedWrite.Succeeded ? rules.Validate(extendedWrite.Data!) : null;
            check(extendedCheck is { StructureMatches: true } && !extendedCheck.Issues.Any(x => x.Severity == "error"), "D22A directory checks mapped payment and adjustment groups");
            var badDate = Invoice.Replace("DTM+137:20261211:102'", "", StringComparison.Ordinal).Replace("UNT+25+M1", "UNT+24+M1", StringComparison.Ordinal);
            check(!rules.Validate(Bytes(badDate)).StructureMatches, "Pinned D22A directory rejects a missing required segment");
        }
        var d96Path = Environment.GetEnvironmentVariable("EINVOICE_TEST_EDIFACT_D96A_ARCHIVE");
        if (d96Path is not null)
        {
            var rules = EdifactDirectoryRules.Load(d96Path, EdifactDirectory.D96A);
            check(rules.Validate(Bytes(d96Text)).StructureMatches, "Pinned D96A directory accepts the supported example");
            var extended = d96.Document! with { Seller = d96.Document!.Seller! with { VatId = "VAT-1", TaxRegistrationId = "FISCAL-1", TaxRegistrationScheme = "FC", ContactName = "Contact", ContactEmail = "test@example.invalid" }, PaymentTerms = "Pay within 30 days", Payment = new InvoicePayment("30", "ACCOUNT-1", "TESTDE01"), PaymentAccountName = "Holder", PaymentAccountIsProprietary = true, PeriodStart = new DateOnly(2026, 11, 1), Adjustments = [new InvoiceAdjustment(false, 2m, 20m, 10m, "42", "Service", "S", 19m, "VAT")], Lines = [d96.Document!.Lines[0] with { SellerItemId = "SELL-1", BuyerItemId = "BUY-1", StandardItemId = "1234567890128", StandardItemScheme = "0160", PurchaseOrderLineId = "1", PeriodEnd = new DateOnly(2026, 11, 30), Adjustments = [new InvoiceAdjustment(true, 1m, null, null, "AAA", "Charge", null, null, null)] }] };
            var extendedWrite = EdifactInvoic.Write(extended, d96.Envelope!, true);
            var extendedCheck = extendedWrite.Succeeded ? rules.Validate(extendedWrite.Data!) : null;
            check(extendedCheck is { StructureMatches: true } && !extendedCheck.Issues.Any(x => x.Severity == "error"), "D96A directory checks mapped payment and adjustment groups");
            check(!rules.Validate(Bytes(Invoice)).StructureMatches, "Pinned directory rejects a different release");
        }
        return 110 + rulesCount;
    }
}
