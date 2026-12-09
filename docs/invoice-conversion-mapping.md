# UBL/CII conversion mapping

This document inventories the **implemented model**, not all fields allowed by UBL, CII, EN 16931 or a national profile. `cbc` and `cac` are UBL common basic and aggregate component namespaces; `rsm`, `ram`, `udt` and `qdt` are CII namespaces. The UBL root is `Invoice` or `CreditNote`; the CII root is `CrossIndustryInvoice`. XML paths in the tables are abbreviated from those roots. Invoice and credit-note line names differ as noted. The converter reads the first modeled singleton, reports additional occurrences and refuses lossy conversion unless explicitly allowed.

## Header and references

| Model field | UBL | CII |
| --- | --- | --- |
| `CustomizationId`, `ProcessId` | `cbc:CustomizationID`, `cbc:ProfileID` | `ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID`, `ram:BusinessProcessSpecifiedDocumentContextParameter/ram:ID` |
| `Id`, `IssueDate`, `TypeCode`, `Note`, `AdditionalNotes` | `cbc:ID`, `cbc:IssueDate`, `cbc:InvoiceTypeCode` or `cbc:CreditNoteTypeCode`, `cbc:Note` | `ExchangedDocument/ram:ID`, `ram:IssueDateTime/udt:DateTimeString`, `ram:TypeCode`, `ram:IncludedNote/ram:Content` |
| `DueDate` | `cbc:DueDate` on Invoice; `cac:PaymentMeans/cbc:PaymentDueDate` on CreditNote | header settlement `ram:SpecifiedTradePaymentTerms/ram:DueDateDateTime/udt:DateTimeString` |
| `DeliveryDate` | `cac:Delivery/cbc:ActualDeliveryDate` | header delivery `ram:ActualDeliverySupplyChainEvent/ram:OccurrenceDateTime/udt:DateTimeString` |
| `PeriodStart`, `PeriodEnd` | `cac:InvoicePeriod/cbc:StartDate`, `cbc:EndDate` | header settlement `ram:BillingSpecifiedPeriod/ram:StartDateTime`, `ram:EndDateTime`, each containing `udt:DateTimeString` |
| `CurrencyCode`, `TaxAccountingCurrencyCode`, `TaxAccountingAmount` | `cbc:DocumentCurrencyCode`, `cbc:TaxCurrencyCode`, `cac:TaxTotal/cbc:TaxAmount` in the accounting currency | header settlement `ram:InvoiceCurrencyCode`, `ram:TaxCurrencyCode`, monetary summation `ram:TaxTotalAmount` in that currency |
| `BuyerReference`, `BuyerAccountingReference` | `cbc:BuyerReference`, `cbc:AccountingCost` | header agreement `ram:BuyerReference`; header settlement `ram:ReceivableSpecifiedTradeAccountingAccount/ram:ID` |
| `PurchaseOrderReference`, `SalesOrderReference` | `cac:OrderReference/cbc:ID`, `cbc:SalesOrderID` | header agreement `ram:BuyerOrderReferencedDocument/ram:IssuerAssignedID`, `ram:SellerOrderReferencedDocument/ram:IssuerAssignedID` |
| `ContractReference` | `cac:ContractDocumentReference/cbc:ID` | header agreement `ram:ContractReferencedDocument/ram:IssuerAssignedID` |
| `DespatchAdviceReference`, `ReceivingAdviceReference` | `cac:DespatchDocumentReference/cbc:ID`, `cac:ReceiptDocumentReference/cbc:ID` | header delivery `ram:DespatchAdviceReferencedDocument/ram:IssuerAssignedID`, `ram:ReceivingAdviceReferencedDocument/ram:IssuerAssignedID` |
| `ReferencedInvoiceId`, `ReferencedInvoiceDate`, `AdditionalInvoiceReferences` | `cac:BillingReference/cac:InvoiceDocumentReference/cbc:ID`, `cbc:IssueDate` | header settlement `ram:InvoiceReferencedDocument/ram:IssuerAssignedID`, `ram:FormattedIssueDateTime/qdt:DateTimeString` |
| `PaymentReference`, `PaymentTerms`, `Payment` | `cac:PaymentMeans/cbc:PaymentID`, `cac:PaymentTerms/cbc:Note`, remaining means fields below | header settlement `ram:PaymentReference`, `ram:SpecifiedTradePaymentTerms/ram:Description`, remaining means fields below |

CII dates written by the model use format `102` and `yyyyMMdd`; UBL dates use `yyyy-MM-dd`. Unrecognized date formats and extra reference fields are not represented. Plain header notes retain their order; the first is `Note`, and later entries use `AdditionalNotes`. A `#CODE#` UBL note prefix maps to CII `SubjectCode`; note content and subject are separate modeled values. An unqualified note starting with such a prefix cannot be represented unambiguously in UBL. Repeated preceding invoice references preserve their order: the first remains in `ReferencedInvoiceId` and `ReferencedInvoiceDate`, and subsequent references use `AdditionalInvoiceReferences`. The first reference must exist before additional entries are written. A missing CII document type cannot silently become an assumed UBL type. A sales-order-only UBL order reference lacks the required buyer order ID and is reported as ambiguous. Payable rounding maps between UBL `PayableRoundingAmount` and CII `RoundingAmount`.

## Parties

UBL parties are below `cac:AccountingSupplierParty/cac:Party` and `cac:AccountingCustomerParty/cac:Party`; CII parties are under header agreement `ram:SellerTradeParty` and `ram:BuyerTradeParty`. The same subset applies to both parties.

| Model field | UBL party | CII party |
| --- | --- | --- |
| `Name`, `TradingName`, `LegalInformation` | `cac:PartyLegalEntity/cbc:RegistrationName`, `cac:PartyName/cbc:Name`, `cac:PartyLegalEntity/cbc:CompanyLegalForm` | `ram:Name`, `ram:SpecifiedLegalOrganization/ram:TradingBusinessName`, `ram:Description` |
| `PartyLocalId` | `cac:PartyIdentification/cbc:ID` without `schemeID` | `ram:ID` |
| `PartyGlobalId`, `PartyGlobalScheme` | `cac:PartyIdentification/cbc:ID` and `@schemeID` | `ram:GlobalID` and `@schemeID` |
| `CompanyId`, `CompanyScheme` | `cac:PartyLegalEntity/cbc:CompanyID` and `@schemeID` | `ram:SpecifiedLegalOrganization/ram:ID` and `@schemeID` |
| `EndpointId`, `EndpointScheme` | `cbc:EndpointID` and `@schemeID` | `ram:URIUniversalCommunication/ram:URIID` and `@schemeID` |
| `VatId` | `cac:PartyTaxScheme/cbc:CompanyID` with `cac:TaxScheme/cbc:ID` = `VAT` | `ram:SpecifiedTaxRegistration/ram:ID[@schemeID='VA']` |
| `Street`, `AdditionalStreet`, `ThirdAddressLine` | `cac:PostalAddress/cbc:StreetName`, `cbc:AdditionalStreetName`, `cac:AddressLine/cbc:Line` | `ram:PostalTradeAddress/ram:LineOne`, `ram:LineTwo`, `ram:LineThree` |
| `City`, `PostalCode`, `Region`, `CountryCode` | postal address `cbc:CityName`, `cbc:PostalZone`, `cbc:CountrySubentity`, `cac:Country/cbc:IdentificationCode` | postal address `ram:CityName`, `ram:PostcodeCode`, `ram:CountrySubDivisionName`, `ram:CountryID` |
| `ContactName`, `ContactTelephone`, `ContactEmail` | `cac:Contact/cbc:Name`, `cbc:Telephone`, `cbc:ElectronicMail` | `ram:DefinedTradeContact/ram:PersonName`, `ram:TelephoneUniversalCommunication/ram:CompleteNumber`, `ram:EmailURIUniversalCommunication/ram:URIID` |

Extra identifiers, unrecognized tax registrations, multiple contacts and other omitted party data are reported as losses. The model currently represents one local and one global identifier per party and one VAT registration. `TaxRegistrationId` maps the distinct FC tax registration for seller or buyer; registrations with other tax schemes remain unsupported.

## Payments, lines and totals

`InvoicePayment.MeansCode`, `AccountId` and `FinancialInstitutionId` map from UBL `cac:PaymentMeans/cbc:PaymentMeansCode`, `cac:PayeeFinancialAccount/cbc:ID`, `cac:FinancialInstitutionBranch/cbc:ID` to CII settlement `ram:SpecifiedTradeSettlementPaymentMeans/ram:TypeCode`, `ram:PayeePartyCreditorFinancialAccount/ram:IBANID` and `ram:PayeeSpecifiedCreditorFinancialInstitution/ram:BICID`. General UBL identifiers cannot automatically be treated as IBAN/BIC and that conversion is reported as ambiguous.

`InvoiceLine.Id`, `LineNote`, `Quantity`, `UnitCode`, `NetAmount`, `BuyerAccountingReference`, `PeriodStart`, `PeriodEnd` and `PurchaseOrderLineId` map to UBL `cac:InvoiceLine` or `cac:CreditNoteLine` ID, note, invoiced/credited quantity, line extension amount, accounting cost, invoice period and order-line reference. In CII they map to each `ram:IncludedSupplyChainTradeLineItem`: `ram:AssociatedDocumentLineDocument`, `ram:SpecifiedLineTradeDelivery`, `ram:SpecifiedLineTradeSettlement` and `ram:SpecifiedLineTradeAgreement/ram:BuyerOrderReferencedDocument`. Line `Description` is the item name, while `ItemDetail` is the distinct item description.

`UnitPrice`, `PriceBaseQuantity` and `PriceBaseUnitCode` map to UBL `cac:Price/cbc:PriceAmount`, `cbc:BaseQuantity` and its `@unitCode`, and CII `ram:NetPriceProductTradePrice/ram:ChargeAmount`, `ram:BasisQuantity` and its `@unitCode`. Line VAT category, percent and scheme map between UBL `cac:Item/cac:ClassifiedTaxCategory` and CII line settlement `ram:ApplicableTradeTax`.

Item buyer, seller and standard identifiers map between UBL item identification aggregates and CII `ram:BuyerAssignedID`, `ram:SellerAssignedID`, `ram:GlobalID`. Item `OriginCountryCode` maps between UBL `cac:OriginCountry/cbc:IdentificationCode` and CII `ram:OriginTradeCountry/ram:ID`. Ordered `InvoiceItemClassification` entries map UBL `cac:CommodityClassification/cbc:ItemClassificationCode` to CII `ram:DesignatedProductClassification/ram:ClassCode`, including `listID` and `listVersionID`.

`InvoiceAdjustment` maps UBL `cac:AllowanceCharge` to CII `ram:SpecifiedTradeAllowanceCharge` at document or line level, preserving charge indicator, amount, base, percent, reason and modeled tax category. `InvoiceTaxSubtotal` maps UBL `cac:TaxTotal/cac:TaxSubtotal` to header settlement `ram:ApplicableTradeTax`, including exemption text/code. `InvoiceTotals` maps UBL `cac:LegalMonetaryTotal` and document-currency `cac:TaxTotal/cbc:TaxAmount` to CII `ram:SpecifiedTradeSettlementHeaderMonetarySummation`. An accounting-currency tax total is separate. Foreign tax subtotals and multiple totals in one currency are reported as losses.

## Conversion contract and limitations

`InvoiceConverter.Convert` first parses bounded XML and gathers unsupported source paths, known type/profile ambiguities and target limitations. It serializes the modeled target and reads it back, comparing all modeled scalars and nested lists. By default any detected loss refuses output. `allowLossy: true` retains the reported losses but permits output, which may be incomplete or invalid; it does not verify XSD, business rules, target profile, document truth or currency conversion. Validate with the explicitly selected trusted target rule package. Unsupported attributes, extensions and extra source occurrences remain in the loss report rather than being silently reclassified.

Known unresolved mappings include arbitrary extensions, additional seller/buyer tax registrations, additional parties, source-specific dates and identifiers, many payment instruments, line-tax amounts, accounting-currency VAT subtotals, and complete national/profile-specific transformations. The table cannot imply that unmapped combinations conform or that unsupported content can be reconstructed. Preserve the source XML for archival and use [invoice model documentation](invoice-model.md) for all public fields.

## Supporting documents (BG-24)

Each `SupportingDocuments` entry maps to UBL `cac:AdditionalDocumentReference` without `cbc:DocumentTypeCode` or CII header-agreement `ram:AdditionalReferencedDocument` with `ram:TypeCode` 916. ID, description and external URI map respectively to UBL `cbc:ID`, `cbc:DocumentDescription`, `cac:Attachment/cac:ExternalReference/cbc:URI` and CII `ram:IssuerAssignedID`, `ram:Name`, `ram:URIID`. Binary content and its `mimeCode`/`filename` attributes map between UBL `cac:Attachment/cbc:EmbeddedDocumentBinaryObject` and CII `ram:AttachmentBinaryObject`. Multiple entries preserve order; non-BG-24 document types and unsupported children are reported as losses. See [model limits](invoice-model.md#supporting-documents).

## Additional parties and payment details

`Payee` maps UBL `PayeeParty` to CII settlement `PayeeTradeParty`. `TaxRepresentative` maps UBL `TaxRepresentativeParty` to CII agreement `SellerTaxRepresentativeTradeParty`; the VAT registration uses UBL tax scheme VAT and CII scheme VA. `Delivery` maps UBL `Delivery/DeliveryLocation` and `DeliveryParty` to CII `ShipToTradeParty`, including the modeled address and location scheme. The deliver-to date remains in `DeliveryDate`.

`PaymentAccountName` maps UBL `PayeeFinancialAccount/Name` to CII `PayeePartyCreditorFinancialAccount/AccountName`. `PaymentCard` maps UBL `CardAccount` to CII `ApplicableTradeSettlementFinancialCard`; UBL `NetworkID` is derived from the first number digit and a conflicting input is reported. `DirectDebit` maps UBL `PaymentMandate/ID` and `PayerFinancialAccount/ID` to CII payment terms `DirectDebitMandateID` and settlement payment means `PayerPartyDebtorFinancialAccount/IBANID`. The conversion reports UBL account-to-IBAN ambiguity. The separate creditor ID maps UBL seller/payee `PartyIdentification/ID[@schemeID="SEPA"]` to CII settlement `CreditorReferenceID`; CII omits the seller/payee placement, and conversion reports that ambiguity. `AdditionalPayments` models further payment instructions; additional UBL payment references and mandates retain their own values but have no separate CII mapping and are reported as conversion losses. CII proprietary credit and debit account identifiers retain their distinction in the model; UBL cannot carry that distinction and conversion reports the loss.

`InvoiceLine.Attributes` maps repeated BG-32 item attribute names and values between UBL `Item/AdditionalItemProperty` and CII `SpecifiedTradeProduct/ApplicableProductCharacteristic`. `GrossUnitPrice` and `PriceDiscountAmount` map BT-148 and BT-147 between UBL price `AllowanceCharge/BaseAmount`, `Amount` and CII `GrossPriceProductTradePrice/ChargeAmount`, `AppliedTradeAllowanceCharge/ActualAmount`. Price-level charges and extra occurrences are reported as losses. These model fields do not substitute for profile validation of mandatory combinations and amounts.

Header BT-11 project reference maps UBL invoice `ProjectReference` or credit-note `AdditionalDocumentReference` type 50 to CII `SpecifiedProcuringProject`; a CII project name different from the reference is reported as a loss when targeting UBL. UBL-to-CII conversion uses the reference as the required project name. BT-17 tender/lot reference maps UBL `OriginatorDocumentReference` to CII additional reference type 50; BT-18 invoiced-object ID and scheme map UBL additional reference type 130 to CII additional reference type 130 and `ReferenceTypeCode`. Distinct type codes preserve the two meanings of type 50 in UBL credit notes and CII. Duplicate singleton references and unmodeled content are reported.

BT-7 `TaxPointDate` maps UBL `TaxPointDate` to CII header tax `TaxPointDate/DateString`; BT-8 `TaxPointDateCode` uses semantic UNTDID 2005 values 3, 35, 432, translated to CII 5, 29, 72. Multiple conflicting CII tax dates or codes are reported; unknown codes are not silently reinterpreted. CII generation needs a tax subtotal to carry these values. The target rule package remains responsible for checking BT-7/BT-8 exclusivity and profile rules.

`InvoiceParty.TaxRegistrationId` maps UBL `PartyTaxScheme` with `TaxScheme/ID` FC to CII `SpecifiedTaxRegistration/ID[@schemeID="FC"]`, independently of the VAT registration. Duplicates and unrecognized schemes are reported.

BT-128 line invoiced-object ID and its scheme map UBL line `DocumentReference` type 130 to CII line settlement `AdditionalReferencedDocument` type 130. Unknown line reference types, additional occurrences and unmodeled content are reported. CII gross price without a price-discount amount cannot be emitted as a UBL price allowance without inventing its required amount; conversion reports the source field as a loss.
