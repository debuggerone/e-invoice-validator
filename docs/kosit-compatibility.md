# Running official KoSIT scenarios

The optional `EInvoice.KoSIT` project executes the official Java engine. It has no dependency on the native validator. Native validation and existing routes remain unchanged. Supply a local Java runtime and use a private directory on a host with restricted network and filesystem access. The adapter verifies the KoSIT 1.6.3 standalone JAR and XRechnung v2026-08-31 archive from the [upstream lock](../resources/rule-packages.lock.json) before starting each process. Keep upstream licenses with the assets.

```bash
python3 scripts/fetch-public-maven.py kosit var/ci/validator-1.6.3-standalone.jar
python3 scripts/fetch-rule-packages.py
einvoice kosit "$(command -v java)" var/ci/validator-1.6.3-standalone.jar \
  -s var/ci/downloads/xrechnung-3.0.2-validator-configuration-2026-08-31.zip \
  -o var/assessment tests/Examples/invalid-invoice-type.xml
```

| Concern | Portable native validation | Optional adapter |
| --- | --- | --- |
| Scenario choice | Registry keyed by syntax, identifiers and version | Official scenarios, order, matching, fallback, custom levels and assessment |
| CLI | `validate` returns 0, 2 or 3 | One file per invocation. Accepted 0, rejected 1, incomplete 3 |
| Configuration | Verified portable assets | `-s` takes the original ZIP. The adapter supplies the extracted scenario and repository arguments to Java. Other configurations are refused. |
| Reports | JSON with native diagnostics | Original XML and escaped HTML summary of the same decision. Use a fresh output directory. |
| Runtime | .NET with optional isolated worker | Local JVM, 512 MiB Java heap, 90 second deadline and 8 MB input limit |

For .NET construct `KositValidator(java, jar, configurationZip, privateWorkRoot)` and call `ValidateAsync(xml, cancellationToken)`. For a separate local HTTP instance configure absolute paths in `EINVOICE_KOSIT_JAVA`, `EINVOICE_KOSIT_JAR`, `EINVOICE_KOSIT_ZIP` and `EINVOICE_KOSIT_WORK`. Keep the native production service separate. POST authenticated XML to `/v1/invoices/kosit?format=xml` or `?format=html`. HTTP 200 means a report exists. Read `X-KoSIT-Decision` for the verdict. Invalid input or an unavailable engine cannot produce an acceptance. The route is an adapter for the documented operations, not a full Java daemon replacement.

The [reference workflow](../.github/workflows/rule-assets.yml) compares official decisions, diagnostics and stages with native output, then checks the adapter on accepted and rejected examples. The Java-backed result is the reference itself and supplies no independent evidence about native coverage.

### What the comparisons establish

| Implementation | Workload and evidence | Interpretation |
| --- | --- | --- |
| KoSIT 1.6.3, XRechnung 2026-08-31 | 94 cases in [v1.1.0](../website/evidence/v1.1.0.json) | Agreement on the recorded corpus. Current CI additionally records semantic XML locations and stage deltas. |
| CEN validation 1.3.17 | 1,140 official assertion cases in the same run | Rule assertions for the listed inputs. |
| Mustang 2.26.0, PHIVE 5.1.1, Rust einvoice-cli 0.4.0, Go | [Fresh process measurements and pins](performance.md) and the versioned JSON observations | Repeated document decisions across distinct rule stacks. Go skips calculation. Compare diagnostic fingerprints only for equivalent workloads. |

Reproduce the native-versus-reference comparison with the [official asset workflow](../.github/workflows/rule-assets.yml). Reproduce the timing observations with the [performance workflow](../.github/workflows/performance.yml). Both preserve the original validator identities and inputs.
