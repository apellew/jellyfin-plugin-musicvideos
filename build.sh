#!/usr/bin/env bash
# Build and test the plugin. Fetches the .NET 10 SDK into .tools/dotnet on first run.
#   ./build.sh            test, then publish Release into artifacts/publish
#   ./build.sh --no-test  publish only
#   ./build.sh zip X.Y.Z.W   test, publish, and make artifacts/<Name>_X.Y.Z.W.zip and its MD5
set -euo pipefail
cd "$(dirname "$0")"
ROOT="$PWD"
DOTNET_DIR="$ROOT/.tools/dotnet"
CHANNEL=10.0
NAME=MusicVideoMetadata

if [[ ! -x "$DOTNET_DIR/dotnet" ]] || ! "$DOTNET_DIR/dotnet" --list-sdks | grep -q "^10\."; then
  mkdir -p "$ROOT/.tools"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$ROOT/.tools/dotnet-install.sh"
  bash "$ROOT/.tools/dotnet-install.sh" --channel "$CHANNEL" --install-dir "$DOTNET_DIR" --no-path
fi
export DOTNET_ROOT="$DOTNET_DIR" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET="$DOTNET_DIR/dotnet"

RUN_TESTS=1; VERSION=""
case "${1:-}" in
  --no-test) RUN_TESTS=0 ;;
  zip) VERSION="${2:?usage: build.sh zip X.Y.Z.W}" ;;
esac

if [[ $RUN_TESTS == 1 ]]; then
  "$DOTNET" test --project tests/Jellyfin.Plugin.MusicVideos.Tests -c Release
fi

PROPS=()
[[ -n "$VERSION" ]] && PROPS=(-p:Version="$VERSION" -p:AssemblyVersion="$VERSION" -p:FileVersion="$VERSION")
rm -rf artifacts/publish
"$DOTNET" publish src/Jellyfin.Plugin.MusicVideos -c Release -o artifacts/publish ${PROPS[@]+"${PROPS[@]}"}

if [[ -n "$VERSION" ]]; then
  bash scripts/package.sh "$VERSION"
fi
