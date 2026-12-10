#!/usr/bin/env bash
set -euo pipefail
sandbox="$GITHUB_WORKSPACE/tests/Fuzz/sandbox.sh"
mkdir -p "$GITHUB_WORKSPACE/var/fuzz/replay" "$GITHUB_WORKSPACE/var/ci/fuzz-canary"
# Expand only the allowlisted corpus inside the namespace.
bash "$sandbox" xml /bin/sh -c 'exec /runtime/dotnet /harness/Fuzz.dll --replay /input/xml/* /fixtures/*.xml'
python3 "$GITHUB_WORKSPACE/tests/Fuzz/generate-xml-properties.py" "$GITHUB_WORKSPACE/var/fuzz/replay/xml-properties"
bash "$sandbox" xml-differential /bin/sh -c 'exec /runtime/dotnet /harness/Fuzz.dll --replay /replay/xml-properties/*'
python3 "$GITHUB_WORKSPACE/tests/Fuzz/generate-other-properties.py" "$GITHUB_WORKSPACE/tests/Fuzz/corpus" "$GITHUB_WORKSPACE/var/fuzz/replay/properties"
for target in mime manifest manifest-json pdf; do
  bash "$sandbox" "$target" /bin/sh -c 'exec /runtime/dotnet /harness/Fuzz.dll --replay /replay/properties/'"$target"'/*'
done
bash "$sandbox" mime /bin/sh -c 'exec /runtime/dotnet /harness/Fuzz.dll --replay /input/mime/*'
bash "$sandbox" manifest /bin/sh -c 'exec /runtime/dotnet /harness/Fuzz.dll --replay /input/manifest/*'
bash "$sandbox" manifest-json /bin/sh -c 'exec /runtime/dotnet /harness/Fuzz.dll --replay /input/manifest-json/*'
qpdf --empty "$GITHUB_WORKSPACE/var/fuzz/replay/empty.pdf"
bash "$sandbox" pdf /bin/sh -c 'exec /runtime/dotnet /harness/Fuzz.dll --replay /input/pdf/* /replay/empty.pdf'
canary="$GITHUB_WORKSPACE/var/ci/fuzz-canary/outside"
printf '%s' 'synthetic-canary' > "$canary"
printf "<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'file://%s'>]><Invoice>&x;</Invoice>" "$canary" > "$GITHUB_WORKSPACE/var/fuzz/replay/file.xml"
printf "<!DOCTYPE Invoice [<!ENTITY x SYSTEM 'http://127.0.0.1:31987/canary'>]><Invoice>&x;</Invoice>" > "$GITHUB_WORKSPACE/var/fuzz/replay/network.xml"
bash "$sandbox" xml-canary /usr/bin/strace -f -e trace=open,openat,openat2,connect -o /replay/access.trace \
  /runtime/dotnet /harness/Fuzz.dll --replay /replay/file.xml /replay/network.xml
if grep -F -e "$canary" -e 'htons(31987)' "$GITHUB_WORKSPACE/var/fuzz/replay/access.trace"; then
  echo 'External canary access was attempted' >&2
  exit 1
fi
# Separately prove that even a direct open from within the namespace fails.
if bash "$sandbox" xml /usr/bin/strace -f -s 4096 -e trace=open,openat,openat2 -o /replay/boundary.trace \
  /usr/bin/python3 -c 'import os, sys; os.close(os.open(sys.argv[1], os.O_RDONLY))' "$canary"; then
  echo 'Outside sandbox file was readable' >&2
  exit 1
fi
if ! grep -F "$canary" "$GITHUB_WORKSPACE/var/fuzz/replay/boundary.trace" | grep -F 'ENOENT'; then
  echo 'Outside sandbox open did not fail as expected' >&2
  exit 1
fi
