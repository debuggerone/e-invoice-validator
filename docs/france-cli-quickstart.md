# French validation CLI quickstart

Run these composite checks with `einvoice` on your `PATH`. Replace the XML
filenames, context flags and control dates with those for your documents.

## Invoice and CDAR

`$package` and `$digest` are shell placeholders for the historical French rule
package path and its independently trusted manifest SHA-256. Alternatively,
replace `--manifest-sha256` with both `--public-key=PATH` and `--signature=PATH`.
Only the built-in manifest pin for the partial 1.5 package allows omission of
external trust options.

```sh
einvoice france-1.5-invoice "$package" invoice.xml --other-processing \
  --manifest-sha256="$digest"

einvoice france-1.5-cdar "$package" cdar.xml --public-platform \
  --manifest-sha256="$digest"
```

Use `--b2c-international` instead for B2C/international processing. For CDAR
addressed to a recipient other than the public platform, use `--other-recipient`.

## Transaction and payment reporting

Both reporting composites require a control date but no rule package. For a
non-seller declaration, replace `--seller-declaration` with `--other-declaration`.

```sh
einvoice france-transaction-reporting-1.5-composite transactions.xml \
  --control-date=2026-12-12 --seller-declaration

einvoice france-payment-reporting-1.5-composite payments.xml \
  --control-date=2026-12-12
```

## Read the result

Check the JSON `Outcome`: `rejected` exits **2** and `incomplete` exits **3**.
None of these four composites establishes full 1.5 conformance, even when no
violation is found. See [French validation](france-e-invoicing.md) for optional
schema checks, code lists and external evidence.

Invalid command usage or options exit **64**. Operational exceptions from these
French commands are reported as incomplete and exit **3**. The four composites
currently do not return **0**: a result without a decisive violation remains
incomplete because coverage is partial.
