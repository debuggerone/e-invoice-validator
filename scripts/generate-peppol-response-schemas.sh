#!/usr/bin/env bash
# Reproduce OpenPeppol's structure generation with its 0.6.1 image pinned by digest.
set -euo pipefail
if [ "$#" -ne 1 ]; then
  echo 'Usage: generate-peppol-response-schemas.sh <clean-poacc-checkout>' >&2
  exit 2
fi
source_dir="$(realpath "$1")"
test "$(git -C "$source_dir" rev-parse HEAD)" = 08e0408427c858f7bebc372ea92f34252f799ce9
test -z "$(git -C "$source_dir" status --porcelain --untracked-files=all)"
test ! -e "$source_dir/target"
mkdir "$source_dir/target"
docker run --rm --user "$(id -u):$(id -g)" --network none \
  -v "$source_dir:/src:ro" -v "$source_dir/target:/src/target" \
  difi/vefa-structure@sha256:fcdf4a433b3f1dda97040a404b3cba251b758941912e2d975d412da017a231c8
test -s "$source_dir/target/generated/T111-basic.sch"
test -s "$source_dir/target/generated/T71-basic.sch"
