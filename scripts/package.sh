#!/usr/bin/env bash
# Packages artifacts/publish into artifacts/MusicVideoMetadata_<version>.zip (the DLL, meta.json,
# LICENSE and banner.png) and writes its MD5 beside it. Run by build.sh zip <version>.
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="${1:?usage: package.sh X.Y.Z.W}"
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "version must be X.Y.Z.W" >&2; exit 1; }
NAME=MusicVideoMetadata
bash scripts/check-licences.sh
STAGE="artifacts/stage/${NAME}_${VERSION}"
rm -rf artifacts/stage; mkdir -p "$STAGE"
cp artifacts/publish/Jellyfin.Plugin.MusicVideos.dll LICENSE "$STAGE/"
cp images/banner-1280x720.png "$STAGE/banner.png"
python3 - "$VERSION" "$STAGE/meta.json" <<'PY'
import json, sys, datetime
version, out = sys.argv[1], sys.argv[2]
meta = json.load(open("src/Jellyfin.Plugin.MusicVideos/meta.json"))
meta["version"] = version
meta["timestamp"] = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.0000000Z")
json.dump(meta, open(out, "w"), indent=2)
PY
ZIP="artifacts/${NAME}_${VERSION}.zip"
rm -f "$ZIP"
( cd "$STAGE" && zip -qX "../../$(basename "$ZIP")" Jellyfin.Plugin.MusicVideos.dll meta.json LICENSE banner.png )
if command -v md5sum >/dev/null; then MD5=$(md5sum "$ZIP" | cut -d' ' -f1); else MD5=$(md5 -q "$ZIP"); fi
echo "$MD5" > "$ZIP.md5"
echo "$ZIP"
echo "md5 $MD5"
