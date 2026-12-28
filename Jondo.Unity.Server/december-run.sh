#!/bin/sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
TARGET=3.8.2.5
CLIENT_INSTALL="$ROOT/../client/08-12-2026"
PUBLISH_DIR="$ROOT/host-artifacts/december-server/$TARGET"
JONDO_EMULATOR_ROOT=${JONDO_EMULATOR_ROOT:-"$ROOT/host-artifacts/december-data/$TARGET"}
if [ ! -f "$JONDO_EMULATOR_ROOT/.jondo-root" ]; then
    printf '%s\n' "No staged emulator data at $JONDO_EMULATOR_ROOT. Set JONDO_EMULATOR_ROOT to a data directory containing .jondo-root." >&2
    exit 1
fi
JONDO_EMULATOR_ROOT=$(CDPATH= cd -- "$JONDO_EMULATOR_ROOT" && pwd)
export JONDO_EMULATOR_ROOT
if [ -z "${JONDO_CLIENT_EXECUTABLE:-}" ] && [ -x "$CLIENT_INSTALL/Dofus.x64" ]; then
    export JONDO_CLIENT_EXECUTABLE="$CLIENT_INSTALL/Dofus.x64"
fi
cd "$ROOT"

dotnet publish Jondo.Unity.Server/Jondo.Unity.Server.csproj \
    -c Release \
    -r linux-x64 \
    -p:SkipTests=true \
    -p:EnableSingleFileAnalyzer=false \
    -p:SkipRootDeploy=true \
    -p:JondoProtocolTarget="$TARGET" \
    -p:IncludeSourceRevisionInInformationalVersion=false \
    -p:EnableSourceLink=false \
    --artifacts-path "$ROOT/host-artifacts/launcher-local" \
    --output "$PUBLISH_DIR" \
    --nologo

exec "$PUBLISH_DIR/Jondo Server" "$@"
