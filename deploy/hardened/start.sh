#!/bin/sh
set -eu
[ "${EINVOICE_TRUST_MODE:-}" = production ] || { echo 'Production rule trust is required' >&2; exit 1; }
[ "${EINVOICE_VALIDATION_WORKER:-}" = /worker/EInvoice.Validation.Worker ] || { echo 'Configured validation worker is required' >&2; exit 1; }
: "${EINVOICE_RULE_PUBLIC_KEY_PATH:?Trusted public key path is required}"
: "${EINVOICE_RULE_SIGNATURE_PATH:?Detached rule signature path is required}"
case "$EINVOICE_RULE_PUBLIC_KEY_PATH" in /*) ;; *) exit 1 ;; esac
case "$EINVOICE_RULE_SIGNATURE_PATH" in /*) ;; *) exit 1 ;; esac
test -r "$EINVOICE_RULE_PUBLIC_KEY_PATH"
test -r "$EINVOICE_RULE_SIGNATURE_PATH"
# Run the same namespace and mount setup used by the validation worker before
# accepting traffic. Unsupported host policy must not silently disable it.
/usr/bin/bwrap --die-with-parent --unshare-all --new-session \
  --proc /proc --dev /dev --tmpfs /tmp \
  --ro-bind /usr /usr --ro-bind-try /lib /lib --ro-bind-try /lib64 /lib64 \
  --ro-bind-try /bin /bin --ro-bind /worker /worker --ro-bind /rules /rules \
  --chdir /tmp -- /bin/sh -c 'test -x /worker/EInvoice.Validation.Worker && test -r /rules/manifest.json'
exec dotnet /app/EInvoice.Api.dll
