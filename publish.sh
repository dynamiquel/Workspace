#!/usr/bin/env sh
# Builds a self-contained, single-file, ReadyToRun app for one RID.
# Usage: ./publish.sh [win-x64|linux-x64|osx-arm64]
set -eu

RID="${1:-linux-x64}"
ROOT="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
OUT="$ROOT/artifacts/$RID"

dotnet publish "$ROOT/src/Workspace.Desktop/Workspace.Desktop.csproj" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:PublishReadyToRun=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:PublishTrimmed=false \
  -o "$OUT"

echo "Published $RID to $OUT"
