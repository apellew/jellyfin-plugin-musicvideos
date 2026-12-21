#!/usr/bin/env bash
# Starts a THROWAWAY jellyfin/jellyfin:12.4 container with the built plugin and dummy media.
#   up.sh <workdir>     (workdir gets config/, cache/ and media/; port 18096)
#   down: docker rm -f jf-mv-e2e
set -euo pipefail
cd "$(dirname "$0")/../.."
W="${1:?usage: up.sh <workdir>}"; mkdir -p "$W"; W="$(cd "$W" && pwd)"
NAME=jf-mv-e2e
docker rm -f "$NAME" >/dev/null 2>&1 || true
[[ -d "$W/media" ]] || bash scripts/e2e/make-media.sh "$W/media"
rm -rf "$W/config/plugins/MusicVideoMetadata_"*
if [[ "${NO_PLUGIN:-}" != 1 ]]; then   # NO_PLUGIN=1: install it from a repository instead
  P="$W/config/plugins/MusicVideoMetadata_0.1.0.0"; mkdir -p "$P"
  cp artifacts/publish/Jellyfin.Plugin.MusicVideos.dll src/Jellyfin.Plugin.MusicVideos/meta.json "$P/"
fi
docker run -d --name "$NAME" -p 127.0.0.1:18096:8096 --add-host=host.docker.internal:host-gateway \
  -v "$W/config:/config" -v "$W/cache:/cache" -v "$W/media:/media/mv" \
  jellyfin/jellyfin:12.4 >/dev/null
echo "started $NAME on http://127.0.0.1:18096"
