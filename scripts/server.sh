#!/usr/bin/env bash
# Run dcc-server (no prompt; REST + WebSocket API, and the web app). Stop it with Ctrl-C.
# Publishes the web app first, so the page at http://localhost:<port>/ is current.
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
# Fail fast if something already answers on the port (the server would only find out after the publish).
if (exec 3<>"/dev/tcp/127.0.0.1/$PORT") 2>/dev/null; then
    OTHER=5080; [ "$PORT" = 5080 ] && OTHER=5081
    echo "Port $PORT is already in use. On a Mac, AirPlay Receiver often holds port 5000." >&2
    echo "Use another port:  scripts/server.sh $CONFIG $OTHER" >&2
    exit 1
fi
if [ -n "${DCC_TOKEN:-}" ]; then echo "Token required (from DCC_TOKEN)."; else echo "No token: the server is open."; fi
echo "Publishing the web app to $WEB_OUT"
publish_web
echo "Serving $CONFIG on http://0.0.0.0:$PORT"
dotnet run --project src/DCCRailway.Server -- "$CONFIG" --urls "http://0.0.0.0:$PORT" --web-root "$WEB_OUT/wwwroot"
