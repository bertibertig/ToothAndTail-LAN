#!/usr/bin/env bash
# Baut die Release-Pakete nach dist/ (braucht die Spieldateien in ./game_files zum Kompilieren).
# Builds the release packages into dist/ (needs the game files in ./game_files to compile).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="${1:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/src/TTLan/TTLan.csproj")}"
DIST="$ROOT/dist"
rm -rf "$DIST" && mkdir -p "$DIST"
dotnet build "$ROOT/src/TTLan/TTLan.csproj" -c Release -nologo -v q
for RID in win-x64 linux-x64; do
  OUT="$DIST/$RID"
  dotnet publish "$ROOT/src/TTLan.Patcher/TTLan.Patcher.csproj" -c Release -r "$RID" --self-contained \
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$OUT" -nologo -v q
  cp "$ROOT/src/TTLan/bin/Release/net46/TTLan.dll" "$OUT/"
  cp "$ROOT/README.md" "$OUT/README-TTLan.md"
  if [[ "$RID" == win-* ]]; then
    cp "$ROOT/packaging/install-windows.bat" "$OUT/TTLan-install.bat"
    cp "$ROOT/packaging/uninstall-windows.bat" "$OUT/TTLan-uninstall.bat"
    NAME="TTLan-v$VERSION-windows.zip"
  else
    cp "$ROOT/packaging/install-linux.sh" "$OUT/TTLan-install.sh"
    cp "$ROOT/packaging/uninstall-linux.sh" "$OUT/TTLan-uninstall.sh"
    chmod +x "$OUT"/*.sh "$OUT/TTLan.Patcher"
    NAME="TTLan-v$VERSION-linux.zip"
  fi
  (cd "$OUT" && zip -q -r "$DIST/$NAME" .)
  echo "-> dist/$NAME"
done
