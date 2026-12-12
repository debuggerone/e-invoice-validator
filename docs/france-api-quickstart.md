# French validation API quickstart

Use a host with the [French validation workers configured](france-e-invoicing.md).
Set `BASE_URL` to the API origin without a trailing slash and `API_TOKEN` to your
bearer token. Use synthetic XML files and replace the example booleans and dates
with the facts for each document.

## Send requests

Each POST requires JSON with `xml` (the original XML bytes encoded as base64)
and a `context` object. This Bash helper uses `base64`, `jq` and `curl` to stream
the request body without putting the document on the command line.

```bash
post_xml() {
  base64 < "$2" | jq -Rs --argjson fields "$3" \
    '$fields + {xml: gsub("[\r\n]"; "")}' |
    curl -sS -i -X POST "$BASE_URL$1" \
      -H "Authorization: Bearer $API_TOKEN" \
      -H 'Content-Type: application/json' --data-binary @-
}

post_xml /v1/invoices/france/invoice invoice.xml \
  '{"context":{"processedAsB2CInternational":false}}'

post_xml /v1/invoices/france/cdar cdar.xml \
  '{"context":{"addressedToPublicPlatform":true}}'

post_xml /v1/invoices/france/transaction-reporting transactions.xml \
  '{"context":{},"controlDate":"2026-12-12"}'

post_xml /v1/invoices/france/payment-reporting payments.xml \
  '{"context":{},"controlDate":"2026-12-12"}'
```

Invoice and CDAR require the explicit boolean shown for each and prohibit
`controlDate`. Both reporting routes require a top-level `controlDate`
(`YYYY-MM-DD`) and accept an empty context when no evidence is supplied.
Only send `schemaDate` (also top-level, `YYYY-MM-DD`) if the host has configured
the corresponding schema. Never include `schema`, `codeLists` or `inputLimits`
in `context`.

## Read the response

**HTTP 200 means the worker returned diagnostics, not that the document passed.**
Read `outcome` and `issues`: `rejected` means a selected check found a decisive
violation; `incomplete` does not establish conformance. Full coverage remains
false: `full15CoverageEstablished` for invoice and CDAR, `fullCoverageEstablished`
for both reports.

For HTTP errors, check the bearer token (`401`) and content type (`415`). A
`400` indicates malformed, duplicate or unknown JSON fields, invalid base64 or
dates, missing route-required context, or a schema date without a configured
schema. A `413` indicates a request body over 40 MB, context metadata over
8,192 UTF-8 bytes, or decoded XML over the selected worker's input limit. A
`503` means the French worker is not configured or did not return a diagnostic
result.

With an isolated worker, `EINVOICE_MAX_VALIDATION_BYTES` sets the decoded XML
limit (default 100 MB, maximum 100 MB). It does not raise the French route's
separate 40 MB JSON request-body limit; base64 encoding means the usable XML
limit in an API request is lower.
