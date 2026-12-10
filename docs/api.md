# HTTP API

When `EINVOICE_QPDF_PATH`, `EINVOICE_VERAPDF_PATH` and `EINVOICE_HYBRID_WORK_PATH` are all configured as absolute trusted paths, `POST /v1/invoices/hybrid/extract` accepts an authenticated `application/pdf` body and returns the embedded CII XML after the configured hybrid checks and independent PDF/A validation. Optional query parameters `level=3a|3b|3u` and `jurisdiction=factur-x|germany` select the validation flavour and association rules. The default is `3b` and `factur-x`; the API request limit is 40 MB. XML business-rule validation is separate. On Windows set `EINVOICE_HYBRID_LIMITER` to the absolute path of the project-owned Job Object launcher and provision a working-volume disk quota. Configure private directory ACLs and trusted versions of all executables. See [hybrid PDF dependencies](hybrid-pdf-dependencies.md).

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

This API uses one configured bearer key and does not provide user or tenant management, rate limiting, distributed key rotation, or persistent invoice storage. Optional validation webhooks and process-local metrics are described below. Deploy it behind a trusted network boundary; it is not a Peppol Access Point.

## Optional validation webhooks

To enqueue notifications for validation requests, configure all three settings: `EINVOICE_WEBHOOK_URL` (trusted operator-selected HTTPS URL), `EINVOICE_WEBHOOK_KEY_BASE64` (base64-encoded random key of at least 32 bytes), and `EINVOICE_WEBHOOK_OUTBOX_PATH` (absolute writable path in the project's `var/` directory, on persistent, restricted storage). With the settings enabled, validation responses include `operationId`; notifications carry the same ID as their event and resource ID. Events distinguish completed from incomplete validation and contain no invoice body or validation result. The application must retrieve or retain the result itself. If enqueueing fails, the request fails instead of silently dropping the notification.

A background worker retries queued notifications every 30 seconds; receivers must deduplicate event IDs. Review the signature, network policy and delivery limitations in [webhooks.md](webhooks.md). Cooperating replicas can share a directory only when its filesystem supports the required cross-process locks and atomic renames, and all replicas use the same receiver, key and capacity. Stop older versions before upgrading the queue. Keep its storage and key outside the container image. For Compose deployments, explicitly add the required settings and a writable volume; the default read-only container configuration does not enable webhooks.

`GET /v1/invoices/metrics` uses the same bearer authentication as the invoice routes and returns Prometheus text-format request counters grouped by operation and HTTP status class, plus valid, invalid and incomplete validation counts. Counters are process-local and reset on restart; they contain neither invoice content nor caller identifiers. Configure the scraper to authenticate and aggregate instances. They are a basic traffic signal, not a substitute for application health, delivery monitoring or audit records.

## Isolated validation

Set `EINVOICE_VALIDATION_WORKER` to the absolute path of the separately published trusted `EInvoice.Validation.Worker` executable to run validation in a child process. The API uses a 30-second timeout, a 512 MB managed-heap cap and a 1 GB working-set monitor; input and output are bounded and the child process tree is terminated on timeout or cancellation. The container image supplies and enables this worker. Without the setting, the API validates in-process. The monitor polls memory and is not a hard operating-system memory limit; apply a container or cgroup limit for a hard boundary. The worker and rule package must be trusted, and subprocess isolation is not a general sandbox.

On Linux, optionally set `EINVOICE_VALIDATION_CGROUP_ROOT` to an absolute, delegated cgroup-v2 directory with the memory controller enabled. The service must have permission to create child cgroups and set their memory controls. With this setting, the worker applies a hard cgroup memory limit before sending invoice data; an invalid or unavailable cgroup fails validation rather than silently dropping the limit. Leave it unset only when an external hard limit or the documented monitoring-only behavior is acceptable.

To enable the Linux filesystem and network namespace for the HTTP API worker, set both `EINVOICE_VALIDATION_BWRAP` to an absolute bubblewrap executable path and `EINVOICE_VALIDATION_WORKER_ROOT` to the absolute directory containing the worker and its runtime files. The process also requires `EINVOICE_VALIDATION_WORKER`. The two sandbox variables must be configured together and the executable must be contained in the mounted worker tree. Bubblewrap failure makes validation incomplete. Consult the worker isolation and cgroup requirements in [architecture.md](architecture.md).

## Optional validation instrumentation

The `EInvoice.Validation` activity source and meter expose `invoice.validate`, `einvoice.validation.results` and `einvoice.validation.duration` (milliseconds). Hosts may attach .NET or OpenTelemetry listeners and exporters; the library installs no exporter and initiates no telemetry network connections. The only outcome values are `valid`, `invalid`, `incomplete` and `error`; no invoice content, identifiers, path, diagnostic text or credentials are recorded. Metrics are process-local. Configure collection and retention in the host, and avoid attaching sensitive tags to the activity. The validation worker uses the same core instrumentation. `EInvoice.SDK.Batch` records bounded queue depth, active worker counts and rejections; `Peppol.Client` records send and retransmit attempts, duration and a limited transport outcome. A receipt is transport evidence, not business acceptance. These instruments do not contain tenant identifiers, invoice content or message IDs. They do not yet cover every queue and Peppol lifecycle.

`GET /readyz` is an unauthenticated, minimal readiness check distinct from liveness: it compares the manifest against the startup fingerprint, verifies that its version matches the configured version, reloads the package with its declared asset hashes, and checks that a configured worker file exists. It returns only `ready` or `not_ready` (503), without filenames or diagnostics. The check is single-flight and each request waits at most three seconds; a slow or failed check returns 503. Completed results are cached for five seconds, so a change can take that long to appear. A timed-out check continues in the background and its completed result can be used by a later request. When webhooks are configured it also checks whether the outbox has capacity. It does not authenticate the manifest's upstream publisher, test a worker launch, or guarantee that files cannot change after the check. Protect health endpoints at the network boundary as appropriate.

See [observability.md](observability.md) for instrumentation names and operational guidance.

The optional webhook outbox holds at most 10,000 pending events by default; `EINVOICE_WEBHOOK_MAX_PENDING` configures a limit from 1 to 100,000. Repeated submission of the same event remains idempotent even at capacity. A full or unavailable outbox produces a 503 from validation rather than pretending that an event was queued. The limit is shared by cooperating instances using the same queue directory.

On host shutdown the API reports not ready and stops admitting invoice requests, then waits for admitted requests until the host shutdown token expires. A request that ignores cancellation can continue running; configure the orchestrator's termination grace period and eventual process termination to bound the process lifetime. The API does not persist in-flight HTTP validation requests, so callers must retry interrupted requests according to their own idempotency policy. During a rolling deployment, direct new traffic to a ready replacement before terminating the old instance. The Kestrel shutdown and overlapping-host regressions must pass in CI on the deployed runtime; they do not prove behavior of an external load balancer or orchestrator.
