#!/usr/bin/env bash
set -eu

# Numeric enum values are not part of the CLI contract, including defined values.
for target in 0 999; do
    status=0
    dotnet run --project src/EInvoice.Cli --no-build -- convert "$target" missing.xml output.xml >/dev/null 2>&1 || status=$?
    if [ "$status" -ne 64 ]; then
        echo "Expected usage exit code for target $target, got $status" >&2
        exit 1
    fi
done
