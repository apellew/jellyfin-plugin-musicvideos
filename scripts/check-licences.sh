#!/usr/bin/env bash
# Fails if the publish folder holds anything we don't ship knowingly. The zip carries only our
# DLL, meta.json, LICENSE and banner.png (see LICENCES.md): a third-party DLL appearing here means a new
# dependency that must be recorded in LICENCES.md first.
set -euo pipefail
cd "$(dirname "$0")/.."
bad=0
for f in artifacts/publish/*; do
  case "$(basename "$f")" in
    Jellyfin.Plugin.MusicVideos.dll|Jellyfin.Plugin.MusicVideos.pdb|Jellyfin.Plugin.MusicVideos.deps.json) ;;
    *) echo "unexpected file in the publish output: $(basename "$f") (record it in LICENCES.md and here first)" >&2; bad=1 ;;
  esac
done
# The deps file must name no runtime package of its own.
python3 - <<'PY' || bad=1
import json, sys
d = json.load(open("artifacts/publish/Jellyfin.Plugin.MusicVideos.deps.json"))
libs = [k for k, v in d.get("libraries", {}).items() if v.get("type") == "package"]
target = next(iter(d["targets"].values()))
shipped = [k for k, v in target.items() if v.get("runtime") and not k.startswith("Jellyfin.Plugin.MusicVideos/")]
if shipped:
    print("packages with runtime files in the publish output:", shipped, file=sys.stderr)
    sys.exit(1)
PY
[[ $bad == 0 ]] && echo "licence check passed: only our own files are shipped"
exit $bad
