#!/usr/bin/env bash
# runtime-deps contains the OS prerequisites, but no dotnet host/SDK/runtime.
set -euo pipefail
executable=$(cd -- "$(dirname -- "${1:?executable required}")" && pwd)/$(basename -- "$1")
version=${2:?version required}
docker run --rm --network none \
  --mount "type=bind,src=$executable,dst=/bundle/monta,readonly" \
  --env EXPECTED_VERSION="$version" \
  --entrypoint /bin/bash mcr.microsoft.com/dotnet/runtime-deps:10.0-noble -euc '
    ! command -v dotnet
    export HOME=/tmp/monta-user XDG_DATA_HOME=/tmp/monta-user/data
    mkdir -p "$XDG_DATA_HOME"
    cd "$HOME"
    test "$(/bundle/monta --version)" = "$EXPECTED_VERSION"
    /bundle/monta --help | grep -q charge-points
    /bundle/monta auth status --json > status.json
    grep -q "\"state\":\"signed_out\"" status.json
    code=0
    /bundle/monta charges start --charge-point-id 1 --json > error.json || code=$?
    test "$code" = 2
    grep -q "\"code\":\"invalid_arguments\"" error.json
  '
