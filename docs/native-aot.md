# NativeAOT frontend

`EInvoice.NativeCli` is a small NativeAOT command-line frontend for the existing framed validation-worker protocol. It does not compile SaxonCS or the validation engine into native code. The supplied worker must be an independently built, trusted self-contained `EInvoice.Validation.Worker` executable with its managed runtime and dependencies. Validation still runs through the existing verified schema and Saxon pipeline, and worker errors or incomplete results return exit code `3`; valid and rejected documents return `0` and `2` respectively. There is no alternate rule engine or fallback.

```sh
einvoice-native validate /absolute/path/EInvoice.Validation.Worker /protected/rules VERSION invoice.xml
# Optional authenticated manifest:
einvoice-native validate /absolute/path/EInvoice.Validation.Worker /protected/rules VERSION invoice.xml /protected/public.pem /protected/manifest.sig
```

The frontend bounds input and worker output, clears inherited worker environment variables except the platform's system and temporary paths, and imposes a 30-second deadline. It does not itself enforce the managed supervisor's cgroup, bubblewrap, Windows Job Object, network or filesystem isolation. Use OS-level isolation and resource policy when processing untrusted invoices or stylesheets. The worker executable, package root, trust files and working directory are trusted operator configuration; protect them from unauthorized writes. Unsigned mode requires an independently trusted package directory.

Releases produced from a successful validation batch include `einvoice-native-<rid>-<framework>.zip` bundles. Each contains the native frontend, the corresponding self-contained managed worker, the reviewed dependency and .NET runtime notices, and the CI measurement report. Verify the release provenance with `gh attestation verify BUNDLE.zip --repo debuggerone/e-invoice-validator` and check `SHA256SUMS`, extract the matching bundle, and pass the absolute path of its worker executable to the frontend. Rule packages are acquired separately.

The CI matrix publishes the frontend on Linux x64 and Windows x64 for .NET 10 and 11, compares valid and rejected XRechnung results with the existing managed CLI and records binary size, startup timing and coarse child-memory information. All four combinations passed in the [v0.5.0 validation batch](https://github.com/debuggerone/e-invoice-validator/actions/runs/48622253549). Those measurements include a separate managed worker where stated and are not an end-to-end NativeAOT validation-engine claim. Full SDK, API, Peppol transport and the SaxonCS-backed worker remain managed; their direct NativeAOT/trimming compatibility is not established by this frontend. SaxonCS 13.1 is retained rather than substituted with a different rules engine.

The validation project references `SaxonCS-HE` 13.1.0; the worker references that validation project, whereas the native frontend has no project or package reference to it. [Saxonica documents SaxonCS 13.1 for .NET 10 and later](https://www.saxonica.com/download/dotnet.html). That runtime support does not establish NativeAOT or trimming compatibility. The worker dependency inventory is generated and reviewed during packaging; a new unreviewed runtime dependency fails the packaging step.

| Component | NativeAOT scope | Runtime and platform |
| --- | --- | --- |
| `EInvoice.NativeCli` frontend | NativeAOT publish and managed-result comparison passed in CI | Linux x64 and Windows x64, .NET 10 and 11 |
| `EInvoice.Validation.Worker` and SaxonCS | Managed, self-contained worker; not a native validation engine | Same platform as the frontend |
| SDK, HTTP API and Peppol packages | Direct NativeAOT and trimming compatibility not established | Existing managed targets |
| Other CPU architectures and operating systems | Not covered by this matrix | Requires separate implementation and verification |
