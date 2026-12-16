# Poland — FA(3) and KSeF 2.0

[Polski](#polski) · [Deutsch](#deutsch) · [Ministry specification](https://ksef.podatki.gov.pl/informacje-ogolne-ksef-20/struktura-logiczna-fa-3/) · [API v2](https://api-test.ksef.mf.gov.pl/docs/v2) · [Integration evidence](https://github.com/debuggerone/e-invoice-validator/issues/627)

## Offline processing

Use `EInvoice.Countries.Poland` for documents. It depends on the ERP JSON and XML model packages and has no KSeF network dependency. Prepare the versioned schemas once on a connected machine and mount the resulting directory read-only. The importer retrieves the original [Ministry XSD](https://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd) and its three imported definitions over HTTPS. Both download and runtime loaders pin SHA-256. No upstream schema, Ministry example, signing helper or key is redistributed in NuGet. Upstream terms apply separately.

```sh
python3 scripts/prepare-poland.py var/poland/fa3
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 validate invoice.xml
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 json invoice.xml invoice.json
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 from-json invoice.json generated.xml
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 from-xml invoice-ubl.xml generated.xml
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 cii invoice.xml invoice-cii.xml --allow-lossy
```

```csharp
using EInvoice.Countries.Poland;
using EInvoice.Core;

var fa = new Fa3("/rules/fa3");
var registry = new InvoiceFormatRegistry([new Fa3FormatAdapter(fa)]);
var original = File.ReadAllBytes("invoice.xml");
var findings = fa.Validate(original);
if (findings.Count == 0)
{
    var model = registry.Get("PL-FA(3)-1-0E").Read(original);
    foreach (var path in model.UnsupportedPaths) Console.WriteLine(path);
}
```

Use `Read` and `Write` for native FA(3) XML, including attachments, advances and specialized structures. Keep the original bytes for evidence. Native writing validates a document and can change serialization. Offline checks cover the pinned FA(3) 1-0E schema, NIP checksum, invoice and line numbering, correction references and dates, ordinary net lines, taxable bases, VAT rounding and gross reconciliation. An offline result cannot establish government acceptance or authority to submit.

The shared model maps ordinary VAT invoices and corrections, parties, dates, lines, discounts, VAT categories, tax breakdowns, payment details and references. Use the existing JSON v1 contract with an explicit target syntax. For corrections provide `--original-ksef=NUMBER` or `--outside-ksef` for a source issued outside KSeF. Verify the signed difference amounts before converting a credit note. Use native authoring for advances, settlements, margin procedures, special annotations and other structures beyond the shared model. Inspect every loss before opting into conversion. Target UBL/CII rules require separate validation. CLI exit codes are 0 for success, 2 for rejection, 3 for operational failure and 64 for usage.

## Transport

Install `EInvoice.KSeF` for KSeF API v2. The library uses the Ministry [online session protocol](https://github.com/CIRFMF/ksef-docs/blob/main/sesja-interaktywna.md) over HTTPS. Use `AuthenticateAsync` for a KSeF token or `AuthenticateWithSignatureAsync` with an operator-provided XAdES signer. Authentication yields a temporary bearer token. Protect it like the original credentials. Explicitly select TEST, DEMO or production. The SDK defaults to TEST. Obtain valid credentials separately for each environment.

```sh
export EINVOICE_KSEF_ENVIRONMENT=test
export EINVOICE_KSEF_NIP="$SYNTHETIC_NIP"
export EINVOICE_KSEF_TOKEN_FILE=/run/secrets/ksef-token
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 send invoice.xml submission.json
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 status "$SESSION" "$INVOICE" status.json
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 list "$SESSION" session-invoices.json
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 upo "$SESSION" "$INVOICE" receipt.xml
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 inbox 2026-12-01T00:00:00Z 2026-12-15T00:00:00Z 0 inbox.json
dotnet app/EInvoice.Cli.dll poland var/poland/fa3 download "$KSEF_NUMBER" received.xml
```

Save the session, invoice reference and SHA-256 before further processing. An upload may still be pending. Poll status until code 200 and compare the invoice hash and KSeF number. Retain the original UPO and independently verify its signature where required. On an uncertain submission use the reported session reference and hash to reconcile before retrying. Use `CloseAsync` if closure failed. Respect rate limits, page through received metadata and avoid duplicate submissions. This client uses interactive sessions. Batch ZIP, offline24 and permission administration are separate workflows.

## Local HTTP and Docker

Configure the existing authenticated API as described in [API deployment](api.md). Build the checkout containing the Poland projects. Mount the prepared schema folder read-only and set `EINVOICE_POLAND_SCHEMAS` to its absolute container path. With no setting these endpoints are disabled. The Poland routes execute bounded XML processing in the API process. Restrict HTTP access to trusted callers.

```sh
curl -f -H "Authorization: Bearer $EINVOICE_API_KEY" -H 'Content-Type: application/json' \
  --data-binary @invoice.json http://localhost:8080/v1/invoices/poland/from-json -o invoice.xml
```

POST under `/v1/invoices/poland/` with operation `validate`, `from-json`, `from-xml`, `json`, `ubl`, `credit-note` or `cii`. Optional query fields are `originalKsefNumber`, `originalOutsideKsef` and `allowLossy`. Strict conversion returns 422 on losses. Explicit lossy conversions return a JSON envelope with base64 content and loss paths. Lossless output returns the document directly.

Enable `EINVOICE_KSEF_ENABLE_HTTP=1` only for a dedicated single-organization instance. All authorized API callers share the configured KSeF identity and can submit invoices. Use the environment, NIP and secret file settings above. POST to `/v1/invoices/poland/ksef/send` with XML. For `status`, `list`, `download`, `inbox` and `upo`, repeat the URL-encoded `id` query parameter in CLI argument order, for example `status?id=SESSION&id=INVOICE`. Network submission is always explicit.

## Polski

Pobierz schemat FA(3) poleceniem `python3 scripts/prepare-poland.py var/poland/fa3`. Sprawdź fakturę poleceniem `dotnet app/EInvoice.Cli.dll poland var/poland/fa3 validate faktura.xml`. Moduł dokumentów działa lokalnie. Oryginał zachowaj do celów dowodowych. Konwersja do JSON, UBL lub CII zgłasza pola bez odpowiednika. Przed włączeniem `--allow-lossy` sprawdź listę strat. Przy korekcie podaj numer KSeF faktury pierwotnej albo potwierdź jej wystawienie poza KSeF.

W środowisku TEST używaj wyłącznie danych fikcyjnych. Po wysłaniu zapisz numer sesji, numer referencyjny i skrót dokumentu. Sprawdź status, numer KSeF i pobierz UPO. W razie przerwania połączenia sprawdź listę faktur w sesji przed ponowieniem. Kod 200 w statusie faktury oznacza przyjęcie. Pliku z tokenem nie umieszczaj w repozytorium.

## Deutsch

Die vier amtlichen Schemas einmal mit `python3 scripts/prepare-poland.py var/poland/fa3` bereitstellen. Die Prüfung per `dotnet app/EInvoice.Cli.dll poland var/poland/fa3 validate rechnung.xml` funktioniert danach offline. Für JSON, UBL und CII vor einer verlustbehafteten Ausgabe die gemeldeten Felder prüfen. Bei Korrekturen die KSeF-Nummer der Ursprungsrechnung oder die Ausstellung außerhalb von KSeF ausdrücklich angeben.

Im TEST-System ausschließlich fiktive Daten verwenden. Nach dem Versand Sitzung, Referenz und Prüfsumme speichern. Erst nach Status 200, Hash-Abgleich und zugeteilter KSeF-Nummer von einer angenommenen Rechnung ausgehen. UPO separat abrufen und aufbewahren. Bei Verbindungsabbruch zuerst den Sitzungsinhalt abgleichen.

## Verification

The [Ministry TEST run](https://github.com/debuggerone/e-invoice-validator/actions/runs/49698248259) authenticated with an ephemeral self-signed XAdES seal, submitted one synthetic FA(3), received status 200, compared the downloaded bytes and matched the KSeF number in the UPO. This checks receipt correlation. It does not verify the UPO signature or establish production authorization.

The offline suite uses the [Ministry example archive](https://ksef.podatki.gov.pl/pliki-do-pobrania-ksef-20/) pinned by SHA-256 in the provisioning script. All 26 files are schema examples. Example 1 declares PLN 2,051.00 against PLN 2,050.99 in bases and VAT, so the exact reconciliation check reports `PL-GROSS`. Examples 2 and 18 show paired before/after line numbers. Example 4 applies a PLN 100 unit discount to 20 units, giving a PLN 2,000 line allowance.
