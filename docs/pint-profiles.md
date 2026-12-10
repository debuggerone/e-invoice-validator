# International PINT profiles

The PINT profile package builder currently has definitions for the following separately selected jurisdictions. Each package includes the original, version-pinned shared and jurisdiction-specific stylesheets and code lists plus the verified UBL schemas; it does not silently substitute European BIS rules.

| Jurisdiction and transaction | PINT version | Exact customization identifier | Process identifier |
| --- | --- | --- | --- |
| Japan invoice and credit note | 1.1.3 | `urn:peppol:pint:billing-1@jp-1` or `urn:fdc:peppol:jp:billing:3.0` | `urn:peppol:bis:billing` or `urn:fdc:peppol.eu:2017:poacc:billing:01:1.0` |
| Australia / New Zealand invoice and credit note | 1.1.3 | `urn:peppol:pint:billing-1@aunz-1` | `urn:peppol:bis:billing` |
| Singapore invoice and credit note | 1.4.1 | `urn:peppol:pint:billing-1@sg-1` | `urn:peppol:bis:billing` |
| Malaysia invoice and credit note | 1.3.1 | `urn:peppol:pint:billing-1@my-1` | `urn:peppol:bis:billing` |
| United Arab Emirates invoice and credit note | 1.0.5 | `urn:peppol:pint:billing-1@ae-1` | `urn:peppol:bis:billing` |
| Oman invoice and credit note | 1.0.1 | `urn:peppol:pint:billing-1@om-1` | `urn:peppol:bis:billing` |
| United Arab Emirates self-billed invoice and credit note | 1.0.5 | `urn:peppol:pint:selfbilling-1@ae-1` | `urn:peppol:bis:selfbilling` |
| Oman self-billed invoice and credit note | 1.0.1 | `urn:peppol:pint:selfbilling-1@om-1` | `urn:peppol:bis:selfbilling` |

The source URLs, observed SHA-256 values and supported transaction types are in `resources/pint-1.1.3/sources.json`. Download the pinned public archives with `python3 scripts/fetch-pint-packages.py`; matching local archives are rehashed and reused without a network request, while altered or linked archives are rejected; obtain the pinned KoSIT archive with `python3 scripts/fetch-rule-packages.py`. Then create each local package, for example:

```sh
python3 scripts/prepare-pint-package.py jp var/upstream/pint/jp-1.1.3.zip var/ci/downloads/xrechnung-3.0.2-validator-configuration-2026-08-31.zip var/pint/jp
python3 scripts/prepare-pint-package.py aunz var/upstream/pint/aunz-1.1.3.zip var/ci/downloads/xrechnung-3.0.2-validator-configuration-2026-08-31.zip var/pint/aunz
```

Use the existing CLI or SDK with the resulting directory and the exact jurisdiction version shown above. Archive hashes detect changes to the observed upstream files but are not publisher signatures. The official PINT URLs can change their contents; a mismatch fails closed and needs review. Original rule files, code lists, schemas and examples remain separately licensed upstream material; do not redistribute them merely because they are downloadable. The package builder writes only beneath ignored project-local `var/`.

PINT jurisdictions other than the six listed, other PINT self-billing profiles and national CIUS variants are not covered by these definitions. The CI replay is configured to exercise a positive, a structural negative and an incorrect process identifier for each listed transaction, compare the outcomes with the independently maintained phive validator, and compare positive-case rule findings against a separate Java Saxon execution of the same upstream stylesheets. A wrong process has no matching local profile and is reported as incomplete rather than validated using another registration. Japan's official archive provides an invoice example but no standalone credit-note example; the credit-note case is derived from that invoice and is not an official example. Both Japan transactions use the same published Japan stylesheets, as does [phive 5.1.1](https://github.com/phax/phive-rules/blob/phive-rules-parent-pom-5.1.1/phive-rules-peppol-pint/src/main/java/com/helger/phive/peppol/pint/PeppolValidationPintJP.java). The Saxon comparison checks execution agreement, not independent rule authoring. A configuration or committed fixture is not itself a successful conformance result. Official sources: [Japan PINT](https://docs.peppol.eu/poac/jp/pint-jp/), [Australia/New Zealand PINT](https://docs.peppol.eu/poac/aunz/pint-aunz/), [Singapore PINT](https://docs.peppol.eu/poac/sg/pint-sg/), [Malaysia PINT](https://docs.peppol.eu/poac/my/pint-my/), [UAE PINT 1.0.5](https://docs.peppol.eu/poac/ae/v1.0.5/pint-ae/) and [Oman PINT](https://docs.peppol.eu/poac/om/pint-om/), [UAE self-billing](https://docs.peppol.eu/poac/ae/v1.0.5/pint-ae-sb/) and [Oman self-billing](https://docs.peppol.eu/poac/om/pint-om-sb/).

The configured PINT replay and independent comparisons passed in the [v0.5.0 validation batch](https://github.com/debuggerone/e-invoice-validator/actions/runs/48622253549). The derived Japan credit note omits an invoice-only project reference and uses the UBL credit-note reference order; it remains a derived example rather than an upstream credit-note fixture.

Registration uses exact specification identifiers. The published jurisdiction rules accept some identifiers with additional suffixes; these extensions are not automatically registered and require an explicitly configured profile.

| Inventoried profile | Identifier | Coverage in these definitions |
| --- | --- | --- |
| Generic PINT Billing | `urn:peppol:pint:billing-1` | Not registered |
| European PINT Billing | `urn:peppol:pint:billing-1@en16931-2017@eu-3` | Not registered; the separately supported BIS Billing profile is not interchangeable |
| Japan non-tax invoice | `urn:peppol:pint:nontaxinvoice-1@jp-1` | Not registered |
| Japan self-billing | `urn:peppol:pint:selfbilling-1@jp-1` | Not registered |
| Australia / New Zealand self-billing | `urn:peppol:pint:selfbilling-1@aunz-1` | Not registered |
| National CIUS other than documented existing packages | Varies by jurisdiction | Not covered by these PINT definitions |

Identifiers and business processes are listed in the [official PINT specialization guide](https://docs.peppol.eu/poac/docs/pintdocs/pint/guide/). Unsupported identifiers must not fall through to a superficially similar profile.
