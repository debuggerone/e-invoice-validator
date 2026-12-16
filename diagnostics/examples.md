# Reading a finding

The snippets show the relevant fragment within an existing document. Namespace prefixes refer to UBL Common Basic Components (`cbc`), Common Aggregate Components (`cac`) and CII reusable aggregates (`ram`). Example names and identifiers are synthetic. Always obtain real values from the parties.

| Finding | Incorrect fragment or context | Corrected example |
| --- | --- | --- |
| BR-CL-01, UBL invoice | `<cbc:InvoiceTypeCode>999</cbc:InvoiceTypeCode>` | `<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>` for a commercial invoice |
| BR-DE-15, XRechnung | No buyer reference in the header | `<cbc:BuyerReference>PO-42</cbc:BuyerReference>` when the buyer provided PO-42 |
| BR-06, CII seller | `<ram:SellerTradeParty/>` | `<ram:SellerTradeParty><ram:Name>Example GmbH</ram:Name></ram:SellerTradeParty>` |
| PEPPOL-EN16931-R010 | Only a contact email in the buyer party | `<cbc:EndpointID schemeID="0088">5790001966195</cbc:EndpointID>` for a buyer registered under this example GLN |
| BR-CO-15, EUR 100 net and EUR 19 VAT | `<cbc:TaxInclusiveAmount currencyID="EUR">118.00</cbc:TaxInclusiveAmount>` | `<cbc:TaxInclusiveAmount currencyID="EUR">119.00</cbc:TaxInclusiveAmount>` |

The English and German guidance is original work. Source references are [EN 16931 validation artefacts](https://github.com/ConnectingEurope/eInvoicing-EN16931/releases), [KoSIT XRechnung](https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31) and [Peppol BIS Billing](https://docs.peppol.eu/poacc/billing/3.0/). Shared EN rules apply to ZUGFeRD profiles only where the profile actually emits the same rule with the same meaning. The matrix counts mapped IDs, not formal conformance or a complete solution for every context.
