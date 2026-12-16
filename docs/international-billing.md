# International BIS Billing and bank details

Use these routes when the other party accepts **Peppol BIS Billing 3.1.0**. Each route reads, generates and validates UBL invoices and credit notes and supports conversion from ERP JSON v1 or invoice XML. Either the seller or the buyer must be in the selected market.

These markets share an international document format and have published national IBAN structures. The routes check both. They do not issue domestic fiscal documents such as Brazil’s NF-e or submit transactions to clearance portals such as Saudi Arabia’s ZATCA.

## Choose a route

The route name is the .NET dictionary key, CLI command and REST path segment. Length includes the country code and both check digits.

| Market | Route | Country | IBAN length |
| --- | --- | --- | ---: |
| Bahrain | `bahrain` | BH | 22 |
| Brazil | `brazil` | BR | 29 |
| Costa Rica | `costa-rica` | CR | 22 |
| Dominican Republic | `dominican-republic` | DO | 28 |
| Egypt | `egypt` | EG | 29 |
| El Salvador | `el-salvador` | SV | 28 |
| Guatemala | `guatemala` | GT | 28 |
| Iraq | `iraq` | IQ | 23 |
| Israel | `israel` | IL | 23 |
| Jordan | `jordan` | JO | 30 |
| Kuwait | `kuwait` | KW | 30 |
| Lebanon | `lebanon` | LB | 28 |
| Mauritius | `mauritius` | MU | 30 |
| Nicaragua | `nicaragua` | NI | 28 |
| Pakistan | `pakistan` | PK | 24 |
| Qatar | `qatar` | QA | 29 |
| Saint Lucia | `saint-lucia` | LC | 32 |
| Saudi Arabia | `saudi-arabia` | SA | 24 |
| Seychelles | `seychelles` | SC | 31 |
| Tunisia | `tunisia` | TN | 24 |

## From ERP data to UBL

Use the [ERP JSON v1 contract](erp-json-integration.md) and a [verified BIS package](europe-integration.md). Set the party's country and actual registered electronic address. For example, a Brazilian buyer can have `countryCode` set to `BR` and `endpointScheme` set to `0088` with its GLN in `endpointId`. Use type 380 for an invoice or 381 for a credit note.

```sh
einvoice brazil var/peppol from-json invoice.json invoice.xml
einvoice brazil var/peppol validate invoice.xml
einvoice brazil var/peppol json invoice.xml received.json

curl --fail-with-body -H "Authorization: Bearer $EINVOICE_API_KEY" \
  -H 'Content-Type: application/json' --data-binary @invoice.json \
  http://localhost:8080/v1/invoices/brazil/from-json -o issued.xml
```

The HTTP host must have the verified Peppol package configured. Supply `from-xml` to convert a source document or `ubl` and `cii` to export XML. Review conversion losses before allowing lossy output.

### .NET

Use `EInvoice.Erp` for the routes. Bind the validation callback to your verified rules as in the [regional SDK example](europe-integration.md).

```csharp
var route = EInvoice.Erp.InternationalBilling.Routes["brazil"];
var (validation, output) = await route.ExecuteAsync("from-json", jsonBytes,
    (xml, _) => Task.FromResult(sdk.Validate(xml, "3.1.0")));
if (validation.IsValid && output?.Content is { } xmlBytes)
    await File.WriteAllBytesAsync("invoice.xml", xmlBytes);
```

### Participant identifiers and accounts

- The [OpenPeppol participant list 9.8](https://docs.peppol.eu/edelivery/codelists/v9.8/Peppol%20Code%20Lists%20-%20Participant%20identifier%20schemes%20v9.8.html) defines GLN (`0088`), D-U-N-S (`0060`), LEI (`0199`) and IBAN (`9918`). Use only an address registered by the participant. Payment data never supplies an endpoint automatically. Verify recipient capability separately via SMP.
- The [SWIFT IBAN Registry, release 103](https://www.swift.com/swift-resource/9606/download) defines the national structures. `route.IsValidIban(value)` checks the selected country, character positions, length and MOD 97-10. Supply uppercase electronic format without spaces. Use this method for a field explicitly declared as an IBAN.
- UBL account IDs can also be domestic account numbers. For payee and direct debit accounts starting with a listed country and two digits, the route checks the bank country independently from the trading partner’s country. Other account IDs remain subject to the supplied rule package. A valid checksum establishes neither ownership nor account availability.

[CI fixtures](../tests/National/InternationalRoutes.cs) use synthetic identifiers. The [national workflow](../.github/workflows/national.yml) runs both directions through the pinned rules without contacting a bank or a government service.
