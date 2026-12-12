using System.Xml;
using System.Xml.Linq;
using EInvoice.Validation;

namespace EInvoice.SDK.Invoices;

public sealed record InvoiceConversionResult(byte[]? Xml, IReadOnlyList<string> Losses, IReadOnlyList<Issue> Issues)
{
    public bool Succeeded => Xml is not null && Issues.Count == 0;
}

/// <summary>Converts only modeled fields and refuses silent data loss by default.</summary>
public static class InvoiceConverter
{
    private static void AddExtensionLosses(InvoiceExtension extension, List<string> losses)
    {
        if (extension.Attribute is not null)
        {
            losses.Add(extension.SourcePath + " (CII extension attribute has no UBL mapping)");
            return;
        }
        if (extension.Node is not null)
            Visit(extension.Node, extension.SourcePath);
        void Visit(InvoiceExtensionNode node, string path)
        {
            losses.Add(path + " (CII extension has no UBL mapping)");
            foreach (var attribute in node.Attributes)
                losses.Add(path + "/@" + InvoiceXml.LossPathName(XName.Get(attribute.LocalName, attribute.NamespaceUri)) + " (CII extension attribute has no UBL mapping)");
            var children = node.Content.Where(x => x.Node is not null).Select(x => x.Node!).ToArray();
            var groups = children.GroupBy(x => (x.NamespaceUri, x.LocalName));
            foreach (var group in groups)
            {
                var matching = group.ToArray();
                for (var i = 0; i < matching.Length; i++)
                {
                    var child = matching[i];
                    var name = InvoiceXml.LossPathName(XName.Get(child.LocalName, child.NamespaceUri));
                    Visit(child, path + "/" + name + (matching.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : ""));
                }
            }
        }
    }

    private static bool DecodeUblNoteForConversion(string? text) =>
        text is { Length: >= 5 } && text[0] == '#' && text[4] == '#' && text.AsSpan(1, 3).ToString().All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');

    internal static List<string> CompareModel(InvoiceDocument expected, InvoiceDocument actual)
    {
        var losses = new List<string>();
        CompareValue(NormalizeNotes(expected), NormalizeNotes(actual), "/model");
        return losses;

        static InvoiceDocument NormalizeNotes(InvoiceDocument document)
        {
            static string? Normalize(string? text, string? code) => text is null || code is null || text.StartsWith("#" + code + "#", StringComparison.Ordinal) ? text : "#" + code + "#" + text;
            static InvoiceParty? NormalizeParty(InvoiceParty? party) => party is null ? null : party with
            {
                AdditionalIdentifiers = party.AdditionalIdentifiers.OrderBy(x => x.Scheme is null ? 0 : 1).ToArray(),
                TaxRegistrationScheme = party.TaxRegistrationId is not null ? party.TaxRegistrationScheme ?? "FC" : party.TaxRegistrationScheme
            };
            return document with
            {
                Note = Normalize(document.Note, document.NoteSubjectCode),
                AdditionalNotes = document.AdditionalNotes.Select((note, i) => Normalize(note, document.AdditionalNoteSubjectCodes.Count == 0 ? null : document.AdditionalNoteSubjectCodes[i])!).ToArray(),
                Seller = NormalizeParty(document.Seller),
                Buyer = NormalizeParty(document.Buyer),
                // CII stores the effective header tax point on each tax breakdown.
                // Treat the explicit per-row form as equivalent only when it has
                // exactly the same date and code as the document-wide value.
                TaxSubtotals = document.TaxSubtotals.Select(tax =>
                    tax.HasIndividualTaxPoint && tax.TaxPointDate == document.TaxPointDate && tax.TaxPointDateCode == document.TaxPointDateCode
                        ? tax with { HasIndividualTaxPoint = false, TaxPointDate = null, TaxPointDateCode = null }
                        : tax).ToArray()
            };
        }

        void CompareValue(object? left, object? right, string path)
        {
            if (ReferenceEquals(left, right))
                return;
            // Optional line collections historically treat null and an empty collection alike.
            if (left is null && right is System.Collections.IEnumerable r && right is not string && !r.Cast<object>().Any())
                return;
            if (right is null && left is System.Collections.IEnumerable l && left is not string && !l.Cast<object>().Any())
                return;
            if (left is null || right is null || left.GetType() != right.GetType() && !(left is System.Collections.IEnumerable && right is System.Collections.IEnumerable))
            {
                losses.Add(path + " (changed during serialization)");
                return;
            }
            var type = left.GetType();
            if (left is byte[] leftBytes && right is byte[] rightBytes)
            {
                if (!leftBytes.AsSpan().SequenceEqual(rightBytes))
                    losses.Add(path + " (binary content changed during serialization)");
                return;
            }
            if (left is string || type.IsValueType)
            {
                if (!left.Equals(right))
                    losses.Add(path + " (changed during serialization)");
                return;
            }
            if (left is System.Collections.IEnumerable leftItems && right is System.Collections.IEnumerable rightItems)
            {
                var a = leftItems.Cast<object?>().ToArray();
                var b = rightItems.Cast<object?>().ToArray();
                if (a.Length != b.Length)
                    losses.Add(path + " (count changed during serialization)");
                for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
                    CompareValue(a[i], b[i], path + "[" + i + "]");
                return;
            }
            foreach (var property in type.GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            {
                if (path == "/model" && property.Name == nameof(InvoiceDocument.Syntax))
                    continue;
                if (path == "/model" && property.Name == nameof(InvoiceDocument.AdditionalNoteSubjectCodes))
                {
                    var leftCodes = ((InvoiceDocument)left).AdditionalNoteSubjectCodes;
                    var rightCodes = ((InvoiceDocument)right).AdditionalNoteSubjectCodes;
                    if (leftCodes.All(x => x is null) && rightCodes.All(x => x is null))
                        continue;
                }
                CompareValue(property.GetValue(left), property.GetValue(right), path + "/" + property.Name);
            }
        }
    }

    public static InvoiceConversionResult Convert(byte[] sourceXml, InvoiceSyntax targetSyntax, bool allowLossy = false)
        => ConvertCore(sourceXml, targetSyntax, allowLossy, null);

    /// <summary>Converts under explicit XML input, output and attachment limits.</summary>
    public static InvoiceConversionResult Convert(byte[] sourceXml, InvoiceSyntax targetSyntax, bool allowLossy, InvoiceReadLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return ConvertCore(sourceXml, targetSyntax, allowLossy, limits);
    }

    private static InvoiceConversionResult ConvertCore(byte[] sourceXml, InvoiceSyntax targetSyntax, bool allowLossy, InvoiceReadLimits? limits)
    {
        if (targetSyntax is not (InvoiceSyntax.CrossIndustryInvoice or InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote))
            return new(null, Array.Empty<string>(), [new Issue("conversion", "error", "The target syntax is not an invoice format.")]);
        var parsed = limits is null ? InvoiceXml.Read(sourceXml) : InvoiceXml.Read(sourceXml, limits);
        if (parsed.Document is null)
            return new(null, parsed.UnsupportedPaths, parsed.Issues);
        // A no-op target does not need to reconstruct an incomplete model. Preserve the exact
        // source bytes, including extension and profile data that the model cannot interpret.
        if (parsed.Document.Syntax == targetSyntax)
            return new((byte[])sourceXml.Clone(), Array.Empty<string>(), Array.Empty<Issue>());
        var losses = parsed.UnsupportedPaths.ToList();
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
            foreach (var extension in parsed.Document.Extensions)
                AddExtensionLosses(extension, losses);
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote && parsed.Document.IsTest is not null)
            losses.Add("/CrossIndustryInvoice/ExchangedDocumentContext/TestIndicator/Indicator (no UBL equivalent)");
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
        {
            for (var i = 0; i < parsed.Document.Lines.Count; i++)
            {
                var line = parsed.Document.Lines[i];
                var path = "/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem[" + (i + 1) + "]/SpecifiedLineTradeAgreement/GrossPriceProductTradePrice/BasisQuantity";
                if (line.HasSeparateGrossPriceBase && line.GrossPriceBaseQuantity != line.PriceBaseQuantity)
                    losses.Add(path + " (UBL has one price base)");
                if (line.HasSeparateGrossPriceBase && line.GrossPriceBaseUnitCode != line.PriceBaseUnitCode)
                    losses.Add(path + "/@unitCode (UBL has one price base unit)");
            }
            for (var i = 0; i < parsed.Document.TaxSubtotals.Count; i++)
            {
                var tax = parsed.Document.TaxSubtotals[i];
                var path = "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/ApplicableTradeTax[" + (i + 1) + "]";
                if (tax.HasIndividualTaxPoint && tax.TaxPointDate != parsed.Document.TaxPointDate)
                    losses.Add(path + "/TaxPointDate/DateString (UBL has one document tax point date)");
                if (tax.HasIndividualTaxPoint && tax.TaxPointDateCode != parsed.Document.TaxPointDateCode)
                    losses.Add(path + "/DueDateTypeCode (UBL has one document tax point code)");
            }
        }
        var sourceRoot = parsed.Document.Syntax == InvoiceSyntax.UblCreditNote ? "/CreditNote" : "/Invoice";
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote))
        {
            if (parsed.Document.Seller?.TaxRegistrationScheme is { } sellerScheme && sellerScheme != "FC")
                losses.Add(sourceRoot + "/AccountingSupplierParty/Party/PartyTaxScheme[TaxScheme/ID!='VAT']/TaxScheme/ID (CII maps the non-VAT registration to scheme FC)");
            if (parsed.Document.Buyer?.TaxRegistrationScheme is { } buyerScheme && buyerScheme != "FC")
                losses.Add(sourceRoot + "/AccountingCustomerParty/Party/PartyTaxScheme[TaxScheme/ID!='VAT']/TaxScheme/ID (CII maps the non-VAT registration to scheme FC)");
        }
        for (var i = 0; i < parsed.Document.Lines.Count; i++)
        {
            var line = parsed.Document.Lines[i];
            if (line.TaxCategoryCode is not null)
                continue;
            var index = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var sourceTax = parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice
                ? "/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem[" + index + "]/SpecifiedLineTradeSettlement/ApplicableTradeTax/"
                : sourceRoot + "/" + (parsed.Document.Syntax == InvoiceSyntax.UblCreditNote ? "CreditNoteLine" : "InvoiceLine") + "[" + index + "]/Item/ClassifiedTaxCategory/";
            if (line.TaxPercent is not null)
                losses.Add(sourceTax + (parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "RateApplicablePercent" : "Percent") + " (line tax rate has no category)");
            if (line.TaxSchemeCode is not null)
                losses.Add(sourceTax + (parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "TypeCode" : "TaxScheme/ID") + " (line tax scheme has no category)");
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
            for (var i = 0; i < parsed.Document.Lines.Count; i++)
                if (parsed.Document.Lines[i].GrossUnitPrice is not null && parsed.Document.Lines[i].PriceDiscountAmount is null)
                    losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/IncludedSupplyChainTradeLineItem[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]/SpecifiedLineTradeAgreement/GrossPriceProductTradePrice/ChargeAmount (UBL price allowance requires a discount amount)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && parsed.Document.TaxSubtotals.Count == 0)
        {
            if (parsed.Document.TaxPointDate is not null)
                losses.Add(sourceRoot + "/TaxPointDate (CII requires a tax subtotal to carry the date)");
            if (parsed.Document.TaxPointDateCode is not null)
                losses.Add(sourceRoot + "/InvoicePeriod/DescriptionCode (CII requires a tax subtotal to carry the date code)");
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.ProjectName is not null && parsed.Document.ProjectName != parsed.Document.ProjectReference)
            losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeAgreement/SpecifiedProcuringProject/Name (UBL does not preserve a separate project name)");
        if (parsed.Document.CreditorIdentifier is not null && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote))
            losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/CreditorReferenceID (CII does not identify seller or payee for UBL)");
        if (parsed.Document.CreditorIdentifier is not null && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && targetSyntax == InvoiceSyntax.CrossIndustryInvoice)
            losses.Add(sourceRoot + (parsed.Document.CreditorIdentifierParty == CreditorParty.Payee ? "/PayeeParty" : "/AccountingSupplierParty/Party") + "/PartyIdentification/ID (CII does not preserve the creditor's party placement)");
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
        {
            if (parsed.Document.PaymentAccountIsProprietary)
                losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/SpecifiedTradeSettlementPaymentMeans/PayeePartyCreditorFinancialAccount/ProprietaryID (UBL does not identify the account as proprietary)");
            if (parsed.Document.DirectDebit?.AccountIsProprietary == true)
                losses.Add("/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/SpecifiedTradeSettlementPaymentMeans/PayerPartyDebtorFinancialAccount/ProprietaryID (UBL does not identify the account as proprietary)");
        }
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
        {
            var notes = new[] { parsed.Document.Note }.Concat(parsed.Document.AdditionalNotes).ToArray();
            for (var i = 0; i < notes.Length; i++)
            {
                var subject = i == 0 ? parsed.Document.NoteSubjectCode : parsed.Document.AdditionalNoteSubjectCodes.Count == 0 ? null : parsed.Document.AdditionalNoteSubjectCodes[i - 1];
                if (subject is null && DecodeUblNoteForConversion(notes[i]))
                {
                    var sourcePath = parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice
                        ? "/CrossIndustryInvoice/ExchangedDocument/IncludedNote" + (notes.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "") + "/Content"
                        : sourceRoot + "/Note" + (notes.Length > 1 ? "[" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]" : "");
                    losses.Add(sourcePath + " (unqualified text begins with a UBL note subject prefix)");
                }
            }
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.CustomizationId is { } sourceGuideline &&
            (sourceGuideline.StartsWith("urn:factur-x.eu:", StringComparison.OrdinalIgnoreCase) ||
             sourceGuideline.StartsWith("urn:ferd:", StringComparison.OrdinalIgnoreCase) ||
             sourceGuideline.Contains("#compliant#urn:factur-x.eu:", StringComparison.OrdinalIgnoreCase) ||
             sourceGuideline.Contains("#conformant#urn:factur-x.eu:", StringComparison.OrdinalIgnoreCase)))
            losses.Add("/CrossIndustryInvoice/ExchangedDocumentContext/GuidelineSpecifiedDocumentContextParameter/ID (Factur-X/ZUGFeRD identifier has no automatic UBL profile mapping)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            ((parsed.Document.CustomizationId?.Contains("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) ?? false) ||
             (parsed.Document.ProcessId?.StartsWith("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) ?? false)))
        {
            if (parsed.Document.CustomizationId?.Contains("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) == true)
                losses.Add(sourceRoot + "/CustomizationID (Peppol UBL profile has no automatic CII profile mapping)");
            if (parsed.Document.ProcessId?.StartsWith("urn:fdc:peppol.eu:", StringComparison.OrdinalIgnoreCase) == true)
                losses.Add(sourceRoot + "/ProfileID (Peppol UBL process has no automatic CII profile mapping)");
        }
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Payment?.AccountId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PayeeFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.Payment?.FinancialInstitutionId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PayeeFinancialAccount/FinancialInstitutionBranch/ID (UBL branch identifier is not necessarily a BIC)");
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) &&
            parsed.Document.DirectDebit?.DebitedAccountId is not null)
            losses.Add(sourceRoot + "/PaymentMeans/PaymentMandate/PayerFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
        for (var i = 0; i < parsed.Document.AdditionalPayments.Count; i++)
        {
            var extra = parsed.Document.AdditionalPayments[i];
            var ublPath = sourceRoot + "/PaymentMeans[" + (i + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            var ciiPath = "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeSettlement/SpecifiedTradeSettlementPaymentMeans[" + (i + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && (parsed.Document.Syntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote))
            {
                if (extra.Payment?.AccountId is not null)
                    losses.Add(ublPath + "/PayeeFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
                if (extra.Payment?.FinancialInstitutionId is not null)
                    losses.Add(ublPath + "/PayeeFinancialAccount/FinancialInstitutionBranch/ID (UBL branch identifier is not necessarily a BIC)");
                if (extra.PaymentReference is not null)
                    losses.Add(ublPath + "/PaymentID (additional payment reference has no separate CII mapping)");
                if (extra.MandateId is not null)
                    losses.Add(ublPath + "/PaymentMandate/ID (additional mandate has no separate CII mapping)");
                if (extra.DebitedAccountId is not null)
                    losses.Add(ublPath + "/PaymentMandate/PayerFinancialAccount/ID (UBL account identifier is not necessarily an IBAN)");
            }
            if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && extra.DebitedAccountId is not null)
                losses.Add(ciiPath + "/PayerPartyDebtorFinancialAccount/" + (extra.DebitedAccountIsProprietary ? "ProprietaryID" : "IBANID") + " (CII does not identify a separate UBL mandate for this account)");
            if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && extra.AccountIsProprietary)
                losses.Add(ciiPath + "/PayeePartyCreditorFinancialAccount/ProprietaryID (UBL does not identify the account as proprietary)");
        }
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.SalesOrderReference is not null && parsed.Document.PurchaseOrderReference is null)
            losses.Add(parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "/CrossIndustryInvoice/SupplyChainTradeTransaction/ApplicableHeaderTradeAgreement/SellerOrderReferencedDocument/IssuerAssignedID (UBL requires a buyer order identifier when a sales order reference is present)" : sourceRoot + "/OrderReference/SalesOrderID (UBL requires a buyer order identifier when a sales order reference is present)");
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.TypeCode is null)
            losses.Add("/CrossIndustryInvoice/ExchangedDocument/TypeCode (missing document type requires an assumed target code)");
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice &&
            parsed.Document.TypeCode is not (null or "380" or "381"))
            losses.Add("/CrossIndustryInvoice/ExchangedDocument/TypeCode (invoice type code mapping is not defined)");
        if ((targetSyntax == InvoiceSyntax.UblInvoice && parsed.Document.TypeCode == "381") ||
            (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.TypeCode == "380"))
            losses.Add(parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice ? "/CrossIndustryInvoice/ExchangedDocument/TypeCode (invoice versus credit-note type cannot be changed without loss)" : sourceRoot + (parsed.Document.Syntax == InvoiceSyntax.UblInvoice ? "/InvoiceTypeCode" : "/CreditNoteTypeCode") + " (invoice versus credit-note type cannot be changed without loss)");
        losses = losses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (losses.Count > 0 && !allowLossy)
            return new(null, losses, [new Issue("conversion", "error", "Conversion would discard or reinterpret unsupported invoice data.")]);
        var typeCode = parsed.Document.TypeCode;
        if (targetSyntax == InvoiceSyntax.UblInvoice && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "380" or null)
            typeCode = "380";
        if (targetSyntax == InvoiceSyntax.UblCreditNote && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice && typeCode is "381" or null)
            typeCode = "381";
        var target = parsed.Document with
        {
            Syntax = targetSyntax,
            TypeCode = typeCode
        };
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
            target = target with
            {
                Extensions = Array.Empty<InvoiceExtension>(),
                IsTest = null,
                Lines = target.Lines.Select(x => x with { HasSeparateGrossPriceBase = false, GrossPriceBaseQuantity = null, GrossPriceBaseUnitCode = null, SuppressNetPriceBase = false }).ToArray(),
                TaxSubtotals = target.TaxSubtotals.Select(x => x with { HasIndividualTaxPoint = false, TaxPointDate = null, TaxPointDateCode = null }).ToArray()
            };
        else
            target = target with
            {
                TaxSubtotals = target.TaxSubtotals.Select(x => x.HasIndividualTaxPoint ? x : x with { HasIndividualTaxPoint = true, TaxPointDate = target.TaxPointDate, TaxPointDateCode = target.TaxPointDateCode }).ToArray(),
                Lines = target.Lines.Select(x => !x.HasSeparateGrossPriceBase && (x.GrossUnitPrice is not null || x.PriceDiscountAmount is not null) ? x with { HasSeparateGrossPriceBase = true, GrossPriceBaseQuantity = x.PriceBaseQuantity, GrossPriceBaseUnitCode = x.PriceBaseUnitCode } : x).ToArray()
            };
        target = target with
        {
            Lines = target.Lines.Select(x => x.TaxCategoryCode is null ? x with { TaxPercent = null, TaxSchemeCode = null } : x).ToArray()
        };
        if (target.TaxPointDateCode is not (null or "3" or "35" or "432"))
            target = target with
            {
                TaxPointDateCode = null
            };
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && parsed.Document.Syntax != InvoiceSyntax.CrossIndustryInvoice && target.ProjectReference is not null)
            target = target with
            {
                ProjectName = target.ProjectReference
            };
        if (targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote)
            target = target with
            {
                ProjectName = null
            };
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice)
            target = target with
            {
                CreditorIdentifierParty = null,
                AdditionalPayments = target.AdditionalPayments.Select(x => x with { PaymentReference = null, MandateId = null }).ToArray(),
                Seller = target.Seller?.TaxRegistrationId is null ? target.Seller : (target.Seller! with
                {
                    TaxRegistrationScheme = "FC"
                }),
                Buyer = target.Buyer?.TaxRegistrationId is null ? target.Buyer : (target.Buyer! with
                {
                    TaxRegistrationScheme = "FC"
                })
            };
        if (targetSyntax == InvoiceSyntax.CrossIndustryInvoice && target.TaxSubtotals.Count == 0)
            target = target with
            {
                TaxPointDate = null,
                TaxPointDateCode = null
            };
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && target.CreditorIdentifier is not null && target.CreditorIdentifierParty is null)
            target = target with
            {
                CreditorIdentifier = null
            };
        if ((targetSyntax is InvoiceSyntax.UblInvoice or InvoiceSyntax.UblCreditNote) && parsed.Document.Syntax == InvoiceSyntax.CrossIndustryInvoice)
            target = target with
            {
                PaymentAccountIsProprietary = false,
                DirectDebit = target.DirectDebit is null ? null : target.DirectDebit with
                {
                    AccountIsProprietary = false
                },
                AdditionalPayments = target.AdditionalPayments.Select(x => x with { DebitedAccountId = null, DebitedAccountIsProprietary = false, AccountIsProprietary = false }).ToArray(),
                Lines = target.Lines.Select(x => x.GrossUnitPrice is not null && x.PriceDiscountAmount is null ? x with { GrossUnitPrice = null } : x).ToArray()
            };
        try
        {
            var xml = limits is null ? InvoiceXml.Write(target) : InvoiceXml.Write(target, limits);
            var replay = limits is null ? InvoiceXml.Read(xml) : InvoiceXml.Read(xml, limits);
            if (replay.Document is null)
                return new(null, losses, [new Issue("conversion", "error", "Generated XML could not be read back.")]);
            var roundTripLosses = CompareModel(target, replay.Document);
            roundTripLosses.AddRange(replay.UnsupportedPaths.Select(path => "/target" + path + " (generated target contains unsupported data)"));
            losses.AddRange(roundTripLosses);
            losses = losses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (roundTripLosses.Count != 0 && !allowLossy)
                return new(null, losses, [new Issue("conversion", "error", "Target serialization would change modeled invoice data.")]);
            return new(xml, losses, Array.Empty<Issue>());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or XmlException or InvalidDataException)
        {
            return new(null, losses, [new Issue("conversion", "error", "Target serialization failed: " + ex.Message)]);
        }
    }
}
