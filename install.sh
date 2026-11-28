#!/usr/bin/env bash
# Baut den LAN-Mod und patcht das Spiel.
#   ./install.sh [Spielordner]            (Standard: ./game_files)
#   ./install.sh [Spielordner] --restore  (Original wiederherstellen)
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
GAME="$(realpath "${1:-$ROOT/game_files}")"
if [[ "${2:-}" == "--restore" ]]; then
  dotnet run --project "$ROOT/src/TTLan.Patcher" -c Release -- "$GAME" --restore
  exit 0
fi
dotnet build "$ROOT/src/TTLan/TTLan.csproj" -c Release -p:GameDir="$GAME" -nologo -v q
dotnet run --project "$ROOT/src/TTLan.Patcher" -c Release -- "$GAME" "$ROOT/src/TTLan/bin/Release/net46/TTLan.dll"
