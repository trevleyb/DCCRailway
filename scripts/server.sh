#!/usr/bin/env bash
# Run dcc-server (no prompt; REST + WebSocket API). Stop it with Ctrl-C.
#   scripts/server.sh                    # demo layout copy, port 5000
#   scripts/server.sh <folder> [port]    # your own config folder
# Token: set DCC_TOKEN first to require one, e.g.  DCC_TOKEN=secret scripts/server.sh
# (left unset, the server is open to anyone who can reach the port).
source "$(dirname "$0")/_common.sh"
if [ -n "${1:-}" ]; then
    CONFIG="$1"
else
    ensure_demo_copy
    CONFIG="$DEMO_COPY"
fi
PORT="${2:-5000}"
if [ -n "${DCC_TOKEN:-}" ]; then echo "Token required (from DCC_TOKEN)."; else echo "No token: the server is open."; fi
echo "Serving $CONFIG on http://0.0.0.0:$PORT"
dotnet run --project src/DCCRailway.Server -- "$CONFIG" --urls "http://0.0.0.0:$PORT"
