# Billing 3.1.0 applicability ledger · 22 December 2026

The [monitor](https://github.com/debuggerone/e-invoice-validator/actions/runs/51061090326) ran 213 snippets for 32 IDs. The other 170 IDs below are classified against the locked source. A trigger identifies when a check applies. It is not a claim that every rule fired on a full invoice.

| Rule | Severity | Binding or trigger |
|---|---|---|
| BR-CL-03 | fatal | All amount currency attributes <code>Amount</code> |
| BR-CL-04 | fatal |  <code>DocumentCurrencyCode</code> |
| BR-CL-05 | fatal |  <code>TaxCurrencyCode</code> |
| BR-CL-08 | fatal | Coded note prefix <code>/ubl:Invoice/Note</code> |
| BR-CL-10 | fatal |  <code>PartyIdentification/ID</code> |
| BR-CL-11 | fatal |  <code>PartyLegalEntity/CompanyID</code> |
| BR-CL-21 | fatal |  <code>StandardItemIdentification/ID</code> |
| BR-CL-22 | fatal |  <code>TaxExemptionReasonCode</code> |
| BR-CL-25 | fatal |  <code>EndpointID</code> |
| BR-CL-26 | fatal |  <code>DeliveryLocation/ID</code> |
| BR-CO-09 | fatal | VAT identifier <code>//PartyTaxScheme</code> |
| BR-IG-01 | fatal | IGIC (L) <code>/ubl:Invoice</code> |
| BR-IG-02 | fatal | IGIC (L) <code>/ubl:Invoice</code> |
| BR-IG-03 | fatal | IGIC (L) <code>/ubl:Invoice</code> |
| BR-IG-04 | fatal | IGIC (L) <code>/ubl:Invoice</code> |
| BR-IG-05 | fatal | IGIC (L) <code>InvoiceLine/Item/ClassifiedTaxCategory</code> |
| BR-IG-06 | fatal | IGIC (L) <code>AllowanceCharge</code> |
| BR-IG-07 | fatal | IGIC (L) <code>AllowanceCharge</code> |
| BR-IG-08 | fatal | IGIC (L) <code>/*/TaxTotal/TaxSubtotal/TaxCategory</code> |
| BR-IG-09 | fatal | IGIC (L) <code>/*/TaxTotal/TaxSubtotal/TaxCategory</code> |
| BR-IG-10 | fatal | IGIC (L) <code>/*/TaxTotal/TaxSubtotal/TaxCategory</code> |
| BR-IP-01 | fatal | IPSI (M) <code>/ubl:Invoice</code> |
| BR-IP-02 | fatal | IPSI (M) <code>/ubl:Invoice</code> |
| BR-IP-03 | fatal | IPSI (M) <code>/ubl:Invoice</code> |
| BR-IP-04 | fatal | IPSI (M) <code>/ubl:Invoice</code> |
| BR-IP-05 | fatal | IPSI (M) <code>InvoiceLine/Item/ClassifiedTaxCategory</code> |
| BR-IP-06 | fatal | IPSI (M) <code>AllowanceCharge</code> |
| BR-IP-07 | fatal | IPSI (M) <code>AllowanceCharge</code> |
| BR-IP-08 | fatal | IPSI (M) <code>/*/TaxTotal/TaxSubtotal/TaxCategory</code> |
| BR-IP-09 | fatal | IPSI (M) <code>/*/TaxTotal/TaxSubtotal/TaxCategory</code> |
| BR-IP-10 | fatal | IPSI (M) <code>/*/TaxTotal/TaxSubtotal/TaxCategory</code> |
| DK-R-003 | fatal | Danish domestic <code>CreditNote</code> |
| GR-R-001-1 | fatal | Greek sender <code>/Invoice/ID</code> |
| GR-R-008-2 | fatal | Greek sender <code>/Invoice</code> |
| GR-R-008-3 | fatal | Greek sender <code>AdditionalDocumentReference</code> |
| GR-S-008-1 | warning | Greek sender <code>/Invoice</code> |
| GR-S-011 | warning | Greek sender <code>AccountingSupplierParty</code> |
| IS-R-001 | warning | Icelandic seller <code>CreditNote</code> |
| PEPPOL-EN16931-R141 | fatal | child Party = 1 <code>CreditNote/AccountingCustomerParty</code> |
| PEPPOL-EN16931-R142 | fatal | child PartyLegalEntity = 1 <code>CreditNote/AccountingCustomerParty/Party</code> |
| PEPPOL-EN16931-R143 | fatal | child RegistrationName = 1 <code>CreditNote/AccountingCustomerParty/Party/PartyLegalEntity</code> |
| PEPPOL-EN16931-R144 | fatal | child ID = 1 <code>CreditNote/AccountingCustomerParty/Party/PartyTaxScheme/TaxScheme</code> |
| PEPPOL-EN16931-R145 | fatal | child CompanyID = 1 <code>CreditNote/AccountingCustomerParty/Party/PartyTaxScheme</code> |
| PEPPOL-EN16931-R146 | fatal | child PostalAddress = 1 <code>CreditNote/AccountingCustomerParty/Party</code> |
| PEPPOL-EN16931-R148 | fatal | child Country = 1 <code>CreditNote/AccountingCustomerParty/Party/PostalAddress</code> |
| PEPPOL-EN16931-R149 | fatal | child IdentificationCode = 1 <code>CreditNote/AccountingCustomerParty/Party/PostalAddress/Country</code> |
| PEPPOL-EN16931-R150 | fatal | child EndpointID = 1 <code>CreditNote/AccountingCustomerParty/Party</code> |
| PEPPOL-EN16931-R151 | fatal | child Party = 1 <code>CreditNote/AccountingSupplierParty</code> |
| PEPPOL-EN16931-R152 | fatal | child PartyLegalEntity = 1 <code>CreditNote/AccountingSupplierParty/Party</code> |
| PEPPOL-EN16931-R153 | fatal | child RegistrationName = 1 <code>CreditNote/AccountingSupplierParty/Party/PartyLegalEntity</code> |
| PEPPOL-EN16931-R154 | fatal | child ID = 1 <code>CreditNote/AccountingSupplierParty/Party/PartyTaxScheme/TaxScheme</code> |
| PEPPOL-EN16931-R155 | fatal | child CompanyID = 1 <code>CreditNote/AccountingSupplierParty/Party/PartyTaxScheme</code> |
| PEPPOL-EN16931-R156 | fatal | child PostalAddress = 1 <code>CreditNote/AccountingSupplierParty/Party</code> |
| PEPPOL-EN16931-R158 | fatal | child Country = 1 <code>CreditNote/AccountingSupplierParty/Party/PostalAddress</code> |
| PEPPOL-EN16931-R159 | fatal | child IdentificationCode = 1 <code>CreditNote/AccountingSupplierParty/Party/PostalAddress/Country</code> |
| PEPPOL-EN16931-R160 | fatal | child EndpointID = 1 <code>CreditNote/AccountingSupplierParty/Party</code> |
| PEPPOL-EN16931-R161 | fatal | child URI = 1 <code>CreditNote/AdditionalDocumentReference/Attachment/ExternalReference</code> |
| PEPPOL-EN16931-R162 | fatal | child TaxCategory = 1 <code>CreditNote/AllowanceCharge</code> |
| PEPPOL-EN16931-R164 | fatal | child ID = 1 <code>CreditNote/AllowanceCharge/TaxCategory/TaxScheme</code> |
| PEPPOL-EN16931-R165 | fatal | child ID = 1 <code>CreditNote/AllowanceCharge/TaxCategory</code> |
| PEPPOL-EN16931-R166 | fatal | child InvoiceDocumentReference = 1 <code>CreditNote/BillingReference</code> |
| PEPPOL-EN16931-R167 | fatal | child DocumentTypeCode = 1 <code>CreditNote/CreditNoteLine/DocumentReference</code> |
| PEPPOL-EN16931-R168 | fatal | child Item = 1 <code>CreditNote/CreditNoteLine</code> |
| PEPPOL-EN16931-R169 | fatal | child Value = 1 <code>CreditNote/CreditNoteLine/Item/AdditionalItemProperty</code> |
| PEPPOL-EN16931-R170 | fatal | child ClassifiedTaxCategory = 1 <code>CreditNote/CreditNoteLine/Item</code> |
| PEPPOL-EN16931-R172 | fatal | child ID = 1 <code>CreditNote/CreditNoteLine/Item/ClassifiedTaxCategory/TaxScheme</code> |
| PEPPOL-EN16931-R173 | fatal | child ID = 1 <code>CreditNote/CreditNoteLine/Item/ClassifiedTaxCategory</code> |
| PEPPOL-EN16931-R174 | fatal | child ItemClassificationCode = 1 <code>CreditNote/CreditNoteLine/Item/CommodityClassification</code> |
| PEPPOL-EN16931-R175 | fatal | child IdentificationCode = 1 <code>CreditNote/CreditNoteLine/Item/OriginCountry</code> |
| PEPPOL-EN16931-R176 | fatal | child Name = 1 <code>CreditNote/CreditNoteLine/Item</code> |
| PEPPOL-EN16931-R177 | fatal | child Price = 1 <code>CreditNote/CreditNoteLine</code> |
| PEPPOL-EN16931-R178 | fatal | child CreditedQuantity = 1 <code>CreditNote/CreditNoteLine</code> |
| PEPPOL-EN16931-R179 | fatal | child LineExtensionAmount = 1 <code>CreditNote/CreditNoteLine</code> |
| PEPPOL-EN16931-R181 | fatal | child Country = 1 <code>CreditNote/Delivery/DeliveryLocation/Address</code> |
| PEPPOL-EN16931-R182 | fatal | child IdentificationCode = 1 <code>CreditNote/Delivery/DeliveryLocation/Address/Country</code> |
| PEPPOL-EN16931-R183 | fatal | child PartyName = 1 <code>CreditNote/Delivery/DeliveryParty</code> |
| PEPPOL-EN16931-R184 | fatal | child LineExtensionAmount = 1 <code>CreditNote/LegalMonetaryTotal</code> |
| PEPPOL-EN16931-R185 | fatal | child TaxExclusiveAmount = 1 <code>CreditNote/LegalMonetaryTotal</code> |
| PEPPOL-EN16931-R186 | fatal | child TaxInclusiveAmount = 1 <code>CreditNote/LegalMonetaryTotal</code> |
| PEPPOL-EN16931-R187 | fatal | child CompanyID = 1 <code>CreditNote/PayeeParty/PartyLegalEntity</code> |
| PEPPOL-EN16931-R188 | fatal | child PartyName = 1 <code>CreditNote/PayeeParty</code> |
| PEPPOL-EN16931-R189 | fatal | child ID = 1 <code>CreditNote/PaymentMeans/PayeeFinancialAccount/FinancialInstitutionBranch</code> |
| PEPPOL-EN16931-R190 | fatal | child ID = 1 <code>CreditNote/PaymentMeans/PayeeFinancialAccount</code> |
| PEPPOL-EN16931-R191 | fatal | child ID = 1 <code>CreditNote/PaymentMeans/PaymentMandate/PayerFinancialAccount</code> |
| PEPPOL-EN16931-R192 | fatal | child Note = 1 <code>CreditNote/PaymentTerms</code> |
| PEPPOL-EN16931-R193 | fatal | child PartyName = 1 <code>CreditNote/TaxRepresentativeParty</code> |
| PEPPOL-EN16931-R194 | fatal | child PartyTaxScheme = 1 <code>CreditNote/TaxRepresentativeParty</code> |
| PEPPOL-EN16931-R195 | fatal | child ID = 1 <code>CreditNote/TaxRepresentativeParty/PartyTaxScheme/TaxScheme</code> |
| PEPPOL-EN16931-R196 | fatal | child CompanyID = 1 <code>CreditNote/TaxRepresentativeParty/PartyTaxScheme</code> |
| PEPPOL-EN16931-R197 | fatal | child PostalAddress = 1 <code>CreditNote/TaxRepresentativeParty</code> |
| PEPPOL-EN16931-R199 | fatal | child Country = 1 <code>CreditNote/TaxRepresentativeParty/PostalAddress</code> |
| PEPPOL-EN16931-R200 | fatal | child IdentificationCode = 1 <code>CreditNote/TaxRepresentativeParty/PostalAddress/Country</code> |
| PEPPOL-EN16931-R202 | fatal | child ID = 1 <code>CreditNote/TaxTotal/TaxSubtotal/TaxCategory/TaxScheme</code> |
| PEPPOL-EN16931-R203 | fatal | child ID = 1 <code>CreditNote/TaxTotal/TaxSubtotal/TaxCategory</code> |
| PEPPOL-EN16931-R204 | fatal | child TaxableAmount = 1 <code>CreditNote/TaxTotal/TaxSubtotal</code> |
| PEPPOL-EN16931-R205 | fatal | child CreditNoteTypeCode = 1 <code>CreditNote</code> |
| PEPPOL-EN16931-R206 | fatal | child CustomizationID = 1 <code>CreditNote</code> |
| PEPPOL-EN16931-R207 | fatal | child DocumentCurrencyCode = 1 <code>CreditNote</code> |
| PEPPOL-EN16931-R208 | fatal | child ProfileID = 1 <code>CreditNote</code> |
| PEPPOL-EN16931-R210 | fatal | child Party = 1 <code>Invoice/AccountingCustomerParty</code> |
| PEPPOL-EN16931-R211 | fatal | child PartyLegalEntity = 1 <code>Invoice/AccountingCustomerParty/Party</code> |
| PEPPOL-EN16931-R212 | fatal | child RegistrationName = 1 <code>Invoice/AccountingCustomerParty/Party/PartyLegalEntity</code> |
| PEPPOL-EN16931-R213 | fatal | child ID = 1 <code>Invoice/AccountingCustomerParty/Party/PartyTaxScheme/TaxScheme</code> |
| PEPPOL-EN16931-R214 | fatal | child CompanyID = 1 <code>Invoice/AccountingCustomerParty/Party/PartyTaxScheme</code> |
| PEPPOL-EN16931-R215 | fatal | child PostalAddress = 1 <code>Invoice/AccountingCustomerParty/Party</code> |
| PEPPOL-EN16931-R217 | fatal | child Country = 1 <code>Invoice/AccountingCustomerParty/Party/PostalAddress</code> |
| PEPPOL-EN16931-R218 | fatal | child IdentificationCode = 1 <code>Invoice/AccountingCustomerParty/Party/PostalAddress/Country</code> |
| PEPPOL-EN16931-R219 | fatal | child EndpointID = 1 <code>Invoice/AccountingCustomerParty/Party</code> |
| PEPPOL-EN16931-R220 | fatal | child Party = 1 <code>Invoice/AccountingSupplierParty</code> |
| PEPPOL-EN16931-R221 | fatal | child PartyLegalEntity = 1 <code>Invoice/AccountingSupplierParty/Party</code> |
| PEPPOL-EN16931-R222 | fatal | child RegistrationName = 1 <code>Invoice/AccountingSupplierParty/Party/PartyLegalEntity</code> |
| PEPPOL-EN16931-R223 | fatal | child ID = 1 <code>Invoice/AccountingSupplierParty/Party/PartyTaxScheme/TaxScheme</code> |
| PEPPOL-EN16931-R224 | fatal | child CompanyID = 1 <code>Invoice/AccountingSupplierParty/Party/PartyTaxScheme</code> |
| PEPPOL-EN16931-R225 | fatal | child PostalAddress = 1 <code>Invoice/AccountingSupplierParty/Party</code> |
| PEPPOL-EN16931-R227 | fatal | child Country = 1 <code>Invoice/AccountingSupplierParty/Party/PostalAddress</code> |
| PEPPOL-EN16931-R228 | fatal | child IdentificationCode = 1 <code>Invoice/AccountingSupplierParty/Party/PostalAddress/Country</code> |
| PEPPOL-EN16931-R229 | fatal | child EndpointID = 1 <code>Invoice/AccountingSupplierParty/Party</code> |
| PEPPOL-EN16931-R230 | fatal | child URI = 1 <code>Invoice/AdditionalDocumentReference/Attachment/ExternalReference</code> |
| PEPPOL-EN16931-R231 | fatal | child TaxCategory = 1 <code>Invoice/AllowanceCharge</code> |
| PEPPOL-EN16931-R233 | fatal | child ID = 1 <code>Invoice/AllowanceCharge/TaxCategory/TaxScheme</code> |
| PEPPOL-EN16931-R234 | fatal | child ID = 1 <code>Invoice/AllowanceCharge/TaxCategory</code> |
| PEPPOL-EN16931-R235 | fatal | child InvoiceDocumentReference = 1 <code>Invoice/BillingReference</code> |
| PEPPOL-EN16931-R237 | fatal | child Country = 1 <code>Invoice/Delivery/DeliveryLocation/Address</code> |
| PEPPOL-EN16931-R238 | fatal | child IdentificationCode = 1 <code>Invoice/Delivery/DeliveryLocation/Address/Country</code> |
| PEPPOL-EN16931-R239 | fatal | child PartyName = 1 <code>Invoice/Delivery/DeliveryParty</code> |
| PEPPOL-EN16931-R240 | fatal | child DocumentTypeCode = 1 <code>Invoice/InvoiceLine/DocumentReference</code> |
| PEPPOL-EN16931-R241 | fatal | child Value = 1 <code>Invoice/InvoiceLine/Item/AdditionalItemProperty</code> |
| PEPPOL-EN16931-R242 | fatal | child ClassifiedTaxCategory = 1 <code>Invoice/InvoiceLine/Item</code> |
| PEPPOL-EN16931-R244 | fatal | child ID = 1 <code>Invoice/InvoiceLine/Item/ClassifiedTaxCategory/TaxScheme</code> |
| PEPPOL-EN16931-R245 | fatal | child ID = 1 <code>Invoice/InvoiceLine/Item/ClassifiedTaxCategory</code> |
| PEPPOL-EN16931-R246 | fatal | child ItemClassificationCode = 1 <code>Invoice/InvoiceLine/Item/CommodityClassification</code> |
| PEPPOL-EN16931-R247 | fatal | child IdentificationCode = 1 <code>Invoice/InvoiceLine/Item/OriginCountry</code> |
| PEPPOL-EN16931-R248 | fatal | child Name = 1 <code>Invoice/InvoiceLine/Item</code> |
| PEPPOL-EN16931-R249 | fatal | child Price = 1 <code>Invoice/InvoiceLine</code> |
| PEPPOL-EN16931-R250 | fatal | child InvoicedQuantity = 1 <code>Invoice/InvoiceLine</code> |
| PEPPOL-EN16931-R252 | fatal | child LineExtensionAmount = 1 <code>Invoice/LegalMonetaryTotal</code> |
| PEPPOL-EN16931-R253 | fatal | child TaxExclusiveAmount = 1 <code>Invoice/LegalMonetaryTotal</code> |
| PEPPOL-EN16931-R254 | fatal | child TaxInclusiveAmount = 1 <code>Invoice/LegalMonetaryTotal</code> |
| PEPPOL-EN16931-R255 | fatal | child CompanyID = 1 <code>Invoice/PayeeParty/PartyLegalEntity</code> |
| PEPPOL-EN16931-R256 | fatal | child PartyName = 1 <code>Invoice/PayeeParty</code> |
| PEPPOL-EN16931-R257 | fatal | child ID = 1 <code>Invoice/PaymentMeans/PayeeFinancialAccount/FinancialInstitutionBranch</code> |
| PEPPOL-EN16931-R258 | fatal | child ID = 1 <code>Invoice/PaymentMeans/PayeeFinancialAccount</code> |
| PEPPOL-EN16931-R259 | fatal | child ID = 1 <code>Invoice/PaymentMeans/PaymentMandate/PayerFinancialAccount</code> |
| PEPPOL-EN16931-R260 | fatal | child Note = 1 <code>Invoice/PaymentTerms</code> |
| PEPPOL-EN16931-R261 | fatal | child PartyName = 1 <code>Invoice/TaxRepresentativeParty</code> |
| PEPPOL-EN16931-R262 | fatal | child PartyTaxScheme = 1 <code>Invoice/TaxRepresentativeParty</code> |
| PEPPOL-EN16931-R263 | fatal | child ID = 1 <code>Invoice/TaxRepresentativeParty/PartyTaxScheme/TaxScheme</code> |
| PEPPOL-EN16931-R264 | fatal | child CompanyID = 1 <code>Invoice/TaxRepresentativeParty/PartyTaxScheme</code> |
| PEPPOL-EN16931-R265 | fatal | child PostalAddress = 1 <code>Invoice/TaxRepresentativeParty</code> |
| PEPPOL-EN16931-R267 | fatal | child Country = 1 <code>Invoice/TaxRepresentativeParty/PostalAddress</code> |
| PEPPOL-EN16931-R268 | fatal | child IdentificationCode = 1 <code>Invoice/TaxRepresentativeParty/PostalAddress/Country</code> |
| PEPPOL-EN16931-R270 | fatal | child ID = 1 <code>Invoice/TaxTotal/TaxSubtotal/TaxCategory/TaxScheme</code> |
| PEPPOL-EN16931-R271 | fatal | child ID = 1 <code>Invoice/TaxTotal/TaxSubtotal/TaxCategory</code> |
| PEPPOL-EN16931-R272 | fatal | child TaxableAmount = 1 <code>Invoice/TaxTotal/TaxSubtotal</code> |
| PEPPOL-EN16931-R273 | fatal | child CustomizationID = 1 <code>Invoice</code> |
| PEPPOL-EN16931-R274 | fatal | child DocumentCurrencyCode = 1 <code>Invoice</code> |
| PEPPOL-EN16931-R275 | fatal | child InvoiceTypeCode = 1 <code>Invoice</code> |
| PEPPOL-EN16931-R276 | fatal | child ProfileID = 1 <code>Invoice</code> |
| SK-R-002 | warning | Slovak domestic <code>AccountingSupplierParty/Party/PostalAddress</code> |
| SK-R-003 | warning | Slovak domestic <code>AccountingSupplierParty/Party/PostalAddress</code> |
| SK-R-004 | warning | Slovak domestic <code>AccountingSupplierParty/Party/PostalAddress</code> |
| SK-R-005 | warning | Slovak domestic <code>AccountingCustomerParty/Party/PostalAddress</code> |
| SK-R-006 | warning | Slovak domestic <code>AccountingCustomerParty/Party/PostalAddress</code> |
| SK-R-007 | warning | Slovak domestic <code>AccountingCustomerParty/Party/PostalAddress</code> |
| UBL-CR-674 | warning | Card PAN scheme attribute <code>/ubl:Invoice</code> |
| UBL-SR-25 | fatal |  <code>Delivery</code> |
| UBL-SR-44 | fatal |  <code>/ubl:Invoice</code> |
| UBL-SR-57 | fatal |  <code>/ubl:Invoice</code> |
| UBL-SR-58 | fatal |  <code>PaymentMeans</code> |
| UBL-SR-59 | fatal |  <code>PaymentMeans</code> |
