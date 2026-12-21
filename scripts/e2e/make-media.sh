#!/usr/bin/env bash
# Makes one-second dummy music videos (a colour card and silence) in the common layouts.
# Nothing copyrighted: the files are generated, only their names are song titles.
#   make-media.sh <dir>
set -euo pipefail
OUT="${1:?usage: make-media.sh <dir>}"
mkdir -p "$OUT"
mk() {  # mk <relative path> [creation_time]
  local f="$OUT/$1"; mkdir -p "$(dirname "$f")"
  ffmpeg -loglevel error -y -f lavfi -i "color=c=0x336699:s=320x180:d=1" -f lavfi -i "anullsrc=r=44100:cl=stereo" \
    -t 1 -shortest -c:v libx264 -pix_fmt yuv420p -c:a aac -metadata creation_time="${2:-2026-11-30T12:00:00Z}" "$f"
}
# The convention: Artist/Title/Title [Year].ext
mk "Queen/Bohemian Rhapsody/Bohemian Rhapsody.mp4"
mk "Toto/Africa/Africa [1982].mp4"
mk "Simon & Garfunkel/Mrs. Robinson/Mrs. Robinson (Official Video).mp4"
mk "Queen, David Bowie/Under Pressure/Under Pressure.mp4"
mk "Eminem feat. Rihanna/Love the Way You Lie/Love the Way You Lie.mp4"
mk "ABBA/Waterloo/Waterloo - Eurovision1974.mp4"
# Older layouts that are still read
mk "Toto/Rosanna [HD].mp4"
mk "Queen - Radio Ga Ga.mp4"
mk "Example Artist/WalkingOnAir.mp4"
mk "$(python3 -c 'import unicodedata;print(unicodedata.normalize("NFD","Sigur Rós"))')/Example Song (2005).mp4"
# A collaboration no recording credits: the online modes must leave it alone.
mk "Queen, Toto/Africa/Africa.mp4"
# A hand-written .nfo, which must win.
mk "Hand Edited/Raw Name/Raw Name.mp4"
cat > "$OUT/Hand Edited/Raw Name/Raw Name.nfo" <<'NFO'
<?xml version="1.0" encoding="utf-8" standalone="yes"?>
<musicvideo>
  <title>Title From NFO</title>
  <artist>Artist From NFO</artist>
  <year>1999</year>
  <premiered>1999-01-01</premiered>
</musicvideo>
NFO
