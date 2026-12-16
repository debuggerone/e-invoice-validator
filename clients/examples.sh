#!/usr/bin/env bash
set -euo pipefail
: "${INVOICE_URL:?Set the API base URL}" "${EINVOICE_API_KEY:?Set the API bearer token}"
export INVOICE_XML="$PWD/tests/Conformance/rule-updates/de-r-t02.xml"
export BATCH_JSON='[{"id":"one","xml":"PGludm9pY2UvPg=="},{"id":"two","xml":"PA=="}]'
out="$PWD/var/clients"
mkdir -p "$out"
python3 -B clients/python/example.py
php clients/php/example.php
javac -d "$out" clients/java/*.java
java -cp "$out" Example
(cd clients/go && go run ./example)
npm_config_cache="$out/npm" npx --yes --package typescript@5.8.3 tsc --strict --module commonjs --target es2022 --outDir "$out" clients/typescript/*.ts
cp clients/typescript/example.cjs "$out"
node "$out/example.cjs"
