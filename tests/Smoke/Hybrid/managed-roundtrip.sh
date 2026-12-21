#!/usr/bin/env bash
set -euo pipefail
runtime=$(awk '/^FROM mcr.microsoft.com\/dotnet\/aspnet:/ { print $2 }' Dockerfile)
tools="$PWD/var/dependencies/hybrid"
work="$PWD/var/runtime/hybrid"
fixture="$PWD/tests/Conformance/generated/zugferd-minimum/positive.xml"
mkdir -p "$work/managed"
docker run --rm --network none --read-only --cap-drop ALL --security-opt no-new-privileges \
  --security-opt "seccomp=$PWD/tests/Smoke/Hybrid/no-children.json" --tmpfs /tmp \
  --user "$(id -u):$(id -g)" -v "$PWD/tests/Smoke/bin/Debug/net10.0:/test:ro" \
  -v "$tools/downloads/srgb.icc:/rgb.icc:ro" -v "$fixture:/invoice.xml:ro" \
  -v "$work/managed:/out" "$runtime" dotnet /test/Smoke.dll --managed-roundtrip /rgb.icc /invoice.xml /out/result.pdf
export JAVA_HOME="$tools/jre"
export PATH="$JAVA_HOME/bin:$PATH"
dotnet tests/Smoke/bin/Debug/net10.0/Smoke.dll --managed-verify \
  "$tools/qpdf/bin/qpdf" "$tools/verapdf/verapdf" "$work" "$work/managed/result.pdf" "$fixture"
