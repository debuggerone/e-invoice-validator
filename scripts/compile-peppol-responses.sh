#!/usr/bin/env bash
# Compile the upstream T111/T71 schemas using the pinned CI Schematron compiler.
# The upstream structure generator must already have populated target/generated.
set -euo pipefail
if [ "$#" -ne 4 ]; then
  echo 'Usage: compile-peppol-responses.sh <poacc-checkout> <schematron-checkout> <saxon-jar> <output-dir>' >&2
  exit 2
fi
source_dir="$1"
compiler_dir="$2"
saxon="$3"
output="$4"
test "$(git -C "$source_dir" rev-parse HEAD)" = 08e0408427c858f7bebc372ea92f34252f799ce9
test -z "$(git -C "$source_dir" status --porcelain --untracked-files=no)"
test "$(git -C "$compiler_dir" rev-parse HEAD)" = 77dcd36c53d12ed786c144ece3b2af7694abdc56
test -z "$(git -C "$compiler_dir" status --porcelain --untracked-files=all)"
test "$(wc -c < "$saxon")" -eq 5754909
printf '%s  %s\n' 491d8edf4ec811d15c2b2417b007218b9b938f15e4dfbad004025beb4e70e960 "$saxon" | sha256sum --check --status
test -f "$source_dir/target/generated/T111-basic.sch"
test -f "$source_dir/target/generated/T71-basic.sch"
mkdir -p "$output"
compiler="$compiler_dir/trunk/schematron/code"
for name in T111 T71; do
  java -cp "$saxon" net.sf.saxon.Transform -xi:on -s:"$source_dir/rules/sch/PEPPOLBIS-$name.sch" -xsl:"$compiler/iso_dsdl_include.xsl" -o:"$output/$name.included.xml"
  java -cp "$saxon" net.sf.saxon.Transform -s:"$output/$name.included.xml" -xsl:"$compiler/iso_abstract_expand.xsl" -o:"$output/$name.expanded.xml"
  java -cp "$saxon" net.sf.saxon.Transform -s:"$output/$name.expanded.xml" -xsl:"$compiler/iso_svrl_for_xslt2.xsl" -o:"$output/$name.xslt"
  test -s "$output/$name.xslt"
done
