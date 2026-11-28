#!/usr/bin/env bash
# Startet eine Spielinstanz zum Testen: unsichtbar (Xvfb), stumm, in eigenem Wine-Prefix mit virtuellem Desktop.
# Starts one game instance for testing: invisible (Xvfb), muted, own Wine prefix with a virtual desktop.
#
#   tools/test-instance.sh <display-nr> <tag> <name> [seconds]     e.g. tools/test-instance.sh 91 A Alice 1800
#
# Prefixes are created under $TTLAN_TEST_DIR (default: /tmp/ttlan-test). Screenshot:  DISPLAY=:91 import -window root a.png
# Input (needs focus on the Wine desktop window):
#   DISPLAY=:91 xdotool windowfocus $(DISPLAY=:91 xdotool search --name "Wine Desktop" | head -1) keydown space sleep 0.7 keyup space
set -euo pipefail
N=$1; TAG=$2; NAME=$3; SECS=${4:-1800}
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TEST_DIR="${TTLAN_TEST_DIR:-/tmp/ttlan-test}"
mkdir -p "$TEST_DIR"
printf 'pcm.!default { type null }\nctl.!default { type hw card 0 }\n' > "$TEST_DIR/alsa-null.conf"
export WINEPREFIX="$TEST_DIR/prefix-$TAG" WINEDEBUG=-all
export DISPLAY=:$N
export WINEDLLOVERRIDES="winepulse.drv,winealsa.drv,wineoss.drv,winecoreaudio.drv=d"
export PULSE_SERVER=unix:/nonexistent/pulse PIPEWIRE_REMOTE=/nonexistent/pipewire
export ALSA_CONFIG_PATH="$TEST_DIR/alsa-null.conf"

Xvfb :$N -screen 0 1280x720x24 -nolisten tcp >/dev/null 2>&1 &
XP=$!
trap 'kill $XP 2>/dev/null || true' EXIT
for _ in $(seq 1 50); do [ -e /tmp/.X11-unix/X$N ] && break; sleep 0.1; done

if [ ! -d "$WINEPREFIX" ]; then
  wineboot -i >/dev/null 2>&1
  cat > "$TEST_DIR/test.reg" <<'REG'
REGEDIT4

[HKEY_CURRENT_USER\Software\Wine\Drivers]
"Audio"=""

[HKEY_CURRENT_USER\Software\Wine\Explorer]
"Desktop"="Default"

[HKEY_CURRENT_USER\Software\Wine\Explorer\Desktops]
"Default"="1280x720"
REG
  wine regedit "$TEST_DIR/test.reg"
  wineserver -w
fi

cd "$ROOT/game_files"
timeout "$SECS" wine ToothAndTail.exe --lan-instance "$TAG" --lan-name "$NAME" > "$TEST_DIR/game-$TAG.log" 2>&1 || true
