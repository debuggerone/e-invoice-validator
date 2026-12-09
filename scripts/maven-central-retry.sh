#!/usr/bin/env bash
# Maven -C enforces repository checksums for downloaded artifacts. Fail if
# both Central and the documented GCS mirror cannot resolve the real build.
set -euo pipefail
repo="$GITHUB_WORKSPACE/var/ci/m2"
settings="$GITHUB_WORKSPACE/var/ci/maven-mirror-settings.xml"
mkdir -p "$repo" "$(dirname "$settings")"
cat > "$settings" <<'EOF'
<settings xmlns="http://maven.apache.org/SETTINGS/1.0.0"><mirrors><mirror><id>gcs-central</id><name>GCS mirror of Maven Central</name><url>https://maven-central.storage-download.googleapis.com/maven2/</url><mirrorOf>central</mirrorOf></mirror></mirrors></settings>
EOF
for source in central mirror mirror; do
  find "$repo" -type f -name '*.lastUpdated' -delete
  options=()
  if [[ "$source" == mirror ]]; then options=(-s "$settings"); fi
  if mvn -B -C "${options[@]}" -Dmaven.repo.local="$repo" "$@"; then exit 0; fi
  sleep 3
done
exit 1
