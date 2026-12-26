#!/usr/bin/env bash
# Starts the DCCRailway launcher. In a package it runs the launcher that came with it (DCCRailway.app or dcc-launch
# beside this script), built already. In the source tree it is for working on DCCRailway: it builds the launcher and
# starts it with --debug, which offers to build the server and the web app too.
# No arguments opens its window; any arguments go to it as a command line, e.g. ./launch.sh start, ./launch.sh check.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [[ -x "$ROOT/DCCRailway.app/Contents/MacOS/dcc-launch" ]]; then exec "$ROOT/DCCRailway.app/Contents/MacOS/dcc-launch" "$@"; fi
if [[ -x "$ROOT/dcc-launch" ]]; then exec "$ROOT/dcc-launch" "$@"; fi
if [[ ! -f "$ROOT/DCCRailway.sln" ]]; then
  echo "No launcher here: dcc-launch (or DCCRailway.app) should be beside this script." >&2
  exit 1
fi

DOTNET=""
for d in "${DOTNET_ROOT:-}" "$HOME/.dotnet" /usr/local/share/dotnet /usr/share/dotnet /opt/homebrew/opt/dotnet/libexec; do
  if [[ -n "$d" && -x "$d/dotnet" ]]; then DOTNET="$d/dotnet"; break; fi
done
if [[ -z "$DOTNET" ]] && command -v dotnet >/dev/null 2>&1; then DOTNET="$(command -v dotnet)"; fi
if [[ -z "$DOTNET" ]]; then
  echo "The .NET SDK was not found. Install .NET 11 from https://dotnet.microsoft.com/download and try again." >&2
  exit 1
fi
export DOTNET_ROOT="$(dirname "$DOTNET")"

echo "Building the launcher (debug mode: the source tree)..."
if ! built="$("$DOTNET" build "$ROOT/src/DCCRailway.Launcher" -c Release -nologo -v quiet 2>&1)"; then
  echo "$built" >&2
  echo "The build failed: see the messages above." >&2
  exit 1
fi
exec "$ROOT/src/DCCRailway.Launcher/bin/Release/net11.0/dcc-launch" --debug "$@"
