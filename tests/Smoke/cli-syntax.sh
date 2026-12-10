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

# A missing rule package is an operational failure, not a document rejection.
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- validate var/nonexistent-rule-package 1 var/nonexistent-invoice.xml 2>/dev/null) || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected technical failure exit 3, got $status" >&2
    exit 1
fi
printf '%s' "$output" | python3 -c 'import json,sys; assert json.load(sys.stdin)["outcome"] == "incomplete"'
