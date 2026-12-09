# Manual validation batch

`Validation batch` is started explicitly with `workflow_dispatch`; it has no automatic push or pull-request trigger. Supply `package_version` to produce the intended package version in the same run. If omitted, the package job uses `0.0.0-ci.<run_number>`. The package workflow validates the version before packaging.

For the 57 official examples the protected `test` environment can supply only the pinned XML examples in encrypted secret segments. The provisioning command is `python3 scripts/zugferd-ci-examples.py provision var/ZUGFeRD_2.5.2_DE.zip --repository debuggerone/e-invoice-validator`. It reads the archive privately, selects the 57 entries from the inventory and sends those separately from the rule files. The original archive stays in local `var/`. CI restores the examples in the runner’s temporary working tree and verifies each hash before loading it. Only case identities, verdicts and rule IDs belong in published evidence. A permitted HTTPS source for the original archive can alternatively be supplied via `zugferd_archive_url`. Without either input the five technical profiles are available from the independently pinned file mirror, and the manufacturer-example result remains outstanding.

By default the PDF integration job downloads the pinned qpdf, Temurin JRE, veraPDF and sRGB profile and generates a template from that ICC profile. Set the optional `pdf_config` JSON object with all the following fields to use a separately assembled tool bundle and template:

```json
{
  "bundle_url": "https://example.org/hybrid-bundle",
  "bundle_sha256": "<64 hex digits>",
  "bundle_version": "<bundle version>",
  "qpdf_version": "<qpdf version>",
  "verapdf_version": "<veraPDF version>",
  "java_version": "<Java version>",
  "template_url": "https://example.org/hybrid-template.pdf",
  "template_sha256": "<64 hex digits>",
  "template_is_hybrid": false
}
```

Only use verified, authorized sources and hashes. `template_is_hybrid` may be set to `true` when the supplied verified PDF is a hybrid example from which the job should derive the template. An incomplete custom configuration fails the PDF job. The summary job reports each independent job and does not report overall success when the ZUGFeRD or PDF evidence is missing. Test and CI evidence is tracked in #81; the batch does not itself establish full rule coverage.
