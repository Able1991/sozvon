#!/bin/zsh
# Does Sozvon start on this macOS and put its icon in the menu bar? Installs a DMG into a temp folder, opens it the
# way Finder does, waits, then checks that the process lives and that its status item exists (Accessibility), and
# keeps a screenshot, the menu bar item's frame and the app's log. Clean machines only (CI): the real bundle id.
#   tools/launch_smoke.sh <Sozvon.dmg or URL> <out folder>
set -euo pipefail
cd "$(dirname "$0")/.."
[ -n "${CI:-}" ] || { echo "uses the real app's settings: CI only" >&2; exit 1; }
SRC=$1 OUT=$2
mkdir -p "$OUT"
T=$(mktemp -d /tmp/sozvon-smoke.XXXXXX)
if [[ $SRC == http* ]]; then curl -fsSL -o "$T/Sozvon.dmg" "$SRC"; SRC=$T/Sozvon.dmg; fi
MNT=$(hdiutil attach -nobrowse -readonly "$SRC" | awk -F'\t' '/\/Volumes\//{print $NF}' | tail -1)
ditto "$MNT/Sozvon.app" "$T/Sozvon.app"
hdiutil detach -quiet "$MNT"
sw_vers | tee "$OUT/macos.txt"
pkill -x Sozvon 2>/dev/null || true
open "$T/Sozvon.app"
sleep 25
PID=$(pgrep -x Sozvon | head -1 || true)
screencapture -x "$OUT/screen.png" || true
cp ~/Library/Logs/Sozvon/*.log "$OUT/" 2>/dev/null || true
ls ~/Library/Logs/DiagnosticReports 2>/dev/null | grep -i sozvon | while read -r f; do cp ~/Library/Logs/DiagnosticReports/$f "$OUT/"; done || true
[ -n "$PID" ] || { echo "FAIL: Sozvon is not running 25 s after opening it"; exit 1; }
echo "running, pid $PID"
# The main thread's stack: a hang at launch shows where.
sample "$PID" 2 -file "$OUT/sample.txt" >/dev/null 2>&1 || true
swift tools/menubar_probe.swift "$PID" | tee "$OUT/menubar.txt"
pkill -x Sozvon || true
