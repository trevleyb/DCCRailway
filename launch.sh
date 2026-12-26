#!/usr/bin/env bash
# Starts the DCCRailway launcher from the source tree: builds it (quickly when nothing changed), then runs it.
# No arguments opens its window; any arguments go to it as a command line, e.g. ./launch.sh start, ./launch.sh check.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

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

echo "Building the launcher..."
"$DOTNET" build "$ROOT/src/DCCRailway.Launcher" -c Release -nologo -v quiet -clp:NoSummary
exec "$ROOT/src/DCCRailway.Launcher/bin/Release/net11.0/dcc-launch" "$@"
