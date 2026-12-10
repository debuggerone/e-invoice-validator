#!/usr/bin/env bash
set -euo pipefail
root="$GITHUB_WORKSPACE/var/fuzz/root"
dotnet_path="$(command -v dotnet)"
app="$GITHUB_WORKSPACE/var/fuzz/publish/Fuzz.dll"
mkdir -p "$root" var/fuzz/replay
sandbox() {
  local target="$1"
  shift
  bwrap --unshare-net --ro-bind / / \
    --bind "$GITHUB_WORKSPACE/var/fuzz" "$GITHUB_WORKSPACE/var/fuzz" \
    --bind "$TMPDIR" "$TMPDIR" --clearenv \
    --setenv PATH "$PATH" --setenv DOTNET_ROOT "$DOTNET_ROOT" \
    --setenv DOTNET_CLI_HOME "$DOTNET_CLI_HOME" --setenv TMPDIR "$TMPDIR" \
    --setenv EINVOICE_FUZZ_TARGET "$target" --setenv EINVOICE_FUZZ_ROOT "$root" -- "$@"
}
sandbox xml "$dotnet_path" "$app" --replay tests/Fuzz/corpus/xml/* tests/fixtures/en16931-cii/*.xml
sandbox mime "$dotnet_path" "$app" --replay tests/Fuzz/corpus/mime/*
sandbox manifest "$dotnet_path" "$app" --replay tests/Fuzz/corpus/manifest/*
sandbox manifest-json "$dotnet_path" "$app" --replay tests/Fuzz/corpus/manifest-json/*
qpdf --empty var/fuzz/replay/empty.pdf
sandbox pdf "$dotnet_path" "$app" --replay tests/Fuzz/corpus/pdf/* var/fuzz/replay/empty.pdf
canary="$GITHUB_WORKSPACE/var/fuzz/replay/external-canary"
printf '%s' 'synthetic-canary' > "$canary"
printf "<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'file://%s'>]><Invoice>&x;</Invoice>" "$canary" > var/fuzz/replay/file.xml
printf "<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'http://127.0.0.1:31987/canary'>]><Invoice>&x;</Invoice>" > var/fuzz/replay/network.xml
sandbox xml-canary strace -f -e trace=open,openat,openat2,connect -o "$GITHUB_WORKSPACE/var/fuzz/replay/access.trace" \
  "$dotnet_path" "$app" --replay var/fuzz/replay/file.xml var/fuzz/replay/network.xml
if grep -F -e "$canary" -e 'htons(31987)' var/fuzz/replay/access.trace; then
  echo 'External canary access was attempted' >&2
  exit 1
fi
