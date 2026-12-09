#!/usr/bin/env bash
# Deploy the image from the validated batch on the production Docker host.
set -euo pipefail
artifact=$(realpath "${1:?Expected CI image directory}")
revision=${2:?Expected full Git commit}
[[ "$revision" =~ ^[0-9a-f]{40}$ ]]
: "${EINVOICE_API_KEY:?Set the API key}" "${EINVOICE_RULE_VERSION:?Set the rule version}"
[[ "${EINVOICE_RULE_PACKAGE_PATH:?Set the package directory}" = /* && -f "$EINVOICE_RULE_PACKAGE_PATH/manifest.json" ]]
cd "$(dirname "$0")/.."
(cd "$artifact" && sha256sum --strict --check SHA256SUMS)
expected=$(cat "$artifact/image.id")
[[ "$expected" =~ ^sha256:[0-9a-f]{64}$ ]]
export EINVOICE_API_IMAGE="einvoice-api:git-$revision"
docker image load --input "$artifact/api-image.tar.gz"
[[ "$(docker image inspect --format '{{.Id}}' "$EINVOICE_API_IMAGE")" = "$expected" ]]
[[ "$(docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$expected")" = "$revision" ]]

compose=(docker compose --project-name einvoice --file compose.yaml)
previous=$("${compose[@]}" ps -q api)
previous_image=
if [[ -n "$previous" ]]; then
    previous_image=$(docker inspect --format '{{.Image}}' "$previous")
    docker image tag "$previous_image" einvoice-api:rollback
fi

start_and_wait() {
    "${compose[@]}" up -d --no-build --pull never api || return 1
    local container
    container=$("${compose[@]}" ps -q api)
    [[ -n "$container" ]] || return 1
    for ((attempt=0; attempt<30; attempt++)); do
        [[ "$(docker inspect --format '{{.State.Running}}' "$container")" = true ]] || return 1
        if curl --noproxy '*' --fail --silent --max-time 2 http://127.0.0.1:8080/healthz >/dev/null; then return 0; fi
        sleep 2
    done
    return 1
}

if ! start_and_wait; then
    if [[ -n "$previous_image" ]]; then
        export EINVOICE_API_IMAGE=einvoice-api:rollback
        start_and_wait || { echo 'Deployment and rollback both failed' >&2; exit 1; }
        echo 'Deployment failed. Previous image restored.' >&2
    else
        "${compose[@]}" stop api
        echo 'Initial deployment failed its health check.' >&2
    fi
    exit 1
fi
printf 'Deployed %s (%s)\n' "$revision" "$expected"
