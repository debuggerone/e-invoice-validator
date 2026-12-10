#!/usr/bin/env bash
set -euo pipefail
# Only synthetic inputs and the published harness are exposed to the target.
# Do not mount the checkout, its credentials, the NuGet cache, or runner temp.
target="$1"
shift
: "${GITHUB_WORKSPACE:?}" "${DOTNET_ROOT:?}"
fuzz="$GITHUB_WORKSPACE/var/fuzz"
mkdir -p "$fuzz/work/root" "$fuzz/work/home" "$fuzz/corpus" "$fuzz/artifacts" "$fuzz/replay" "$fuzz/tools"
exec bwrap --unshare-net --unshare-pid --proc /proc --dev /dev --tmpfs /tmp \
  --ro-bind /usr /usr --ro-bind-try /bin /bin --ro-bind-try /lib /lib --ro-bind-try /lib64 /lib64 \
  --ro-bind "$DOTNET_ROOT" /runtime --ro-bind "$fuzz/publish" /harness \
  --ro-bind "$fuzz/tools" /tools --ro-bind "$GITHUB_WORKSPACE/tests/Fuzz/corpus" /input \
  --ro-bind "$GITHUB_WORKSPACE/tests/fixtures/en16931-cii" /fixtures \
  --bind "$fuzz/work" /work --bind "$fuzz/corpus" /corpus \
  --bind "$fuzz/artifacts" /artifacts --bind "$fuzz/replay" /replay \
  --chdir /work --clearenv --setenv PATH /usr/bin:/bin --setenv HOME /work/home \
  --setenv DOTNET_ROOT /runtime --setenv DOTNET_CLI_HOME /work/home --setenv TMPDIR /tmp \
  --setenv EINVOICE_FUZZ_TARGET "$target" --setenv EINVOICE_FUZZ_ROOT /work/root -- "$@"
