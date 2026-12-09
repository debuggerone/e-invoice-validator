# HTTP API

`src/EInvoice.Api` exposes versioned invoice operations over HTTP. Configure all three environment variables before starting the service:

- `EINVOICE_API_KEY`: required bearer token. Requests without the exact token are rejected.
- `EINVOICE_RULE_PACKAGE_PATH`: trusted local rule package loaded at startup. The package loader verifies its declared assets.
- `EINVOICE_RULE_VERSION`: rule version used by `POST /v1/invoices/validate`.

The service provides an unauthenticated `GET /healthz` endpoint and these bearer-authenticated routes:

| Route | Request | Response |
| --- | --- | --- |
| `POST /v1/invoices/inspect` | XML body | Parsed model, unsupported paths and diagnostics |
| `POST /v1/invoices/validate` | XML body | Validation completeness, verdict and diagnostics |
| `POST /v1/invoices/convert?target=UblInvoice` | XML body; optional `allowLossy=true` | Converted XML, or loss diagnostics |

Send invoice bodies as `application/xml`, `text/xml` or an `application/*+xml` media type. Request bodies are limited to 40 MB. XML parsing rejects DTDs and external entities. A `422` response means the invoice could not be parsed or the requested conversion would lose data; a completed validation returns `200` with `isValid: false` when rules report errors.

This API is an initial local-service surface. It does not yet provide user or tenant management, rate limiting, webhooks, persistence, distributed key rotation, deployment manifests, or operational monitoring. Keep it behind a trusted network boundary until those controls are implemented. It is not a Peppol Access Point.
