#!/usr/bin/env bash
# Run dcc-server (no prompt; REST + WebSocket API, and the web app). Stop it with Ctrl-C.
# Publishes the web app first, so the page at http://localhost:<port>/ is current.
#   scripts/server.sh                    # demo layout copy, on its railway.json "port", else port 80
#   scripts/server.sh <folder> [port]    # your own config folder; a port given here is passed as --port
# With no port given, none is passed: the folder's railway.json "port" applies, else the server's default, 80.
# (On Linux, port 80 needs root or CAP_NET_BIND_SERVICE: give a port such as 8080 instead.)
# Token: set DCC_TOKEN first to require one, e.g.  DCC_TOKEN=secret scripts/server.sh
# (left unset, the server is open to anyone who can reach the port).
source "$(dirname "$0")/_common.sh"
if [ -n "${1:-}" ]; then
    CONFIG="$1"
else
    ensure_demo_copy
    CONFIG="$DEMO_COPY"
fi
PORT_ARGS=()
if [ -n "${2:-}" ]; then
    PORT="$2"
    PORT_ARGS=(--port "$PORT")
else
    # The port the server will use: railway.json's "port" (a plain number), else 80.
    # Newlines are removed first, so a file written on one line works too.
    PORT="$(tr -d '\n\r' < "$CONFIG/railway.json" 2>/dev/null | grep -o '"port"[[:space:]]*:[[:space:]]*[0-9]*' | grep -o '[0-9]*$' | head -n 1)"
    PORT="${PORT:-80}"
fi
# Fail fast if something already answers on the port (the server would only find out after the publish).
if (exec 3<>"/dev/tcp/127.0.0.1/$PORT") 2>/dev/null; then
    OTHER=8080; [ "$PORT" = 8080 ] && OTHER=8081
    echo "Port $PORT is already in use." >&2
    echo "Use another port:  scripts/server.sh $CONFIG $OTHER  (or set \"port\" in $CONFIG/railway.json)" >&2
    exit 1
fi
if [ -n "${DCC_TOKEN:-}" ]; then echo "Token required (from DCC_TOKEN)."; else echo "No token: the server is open."; fi
echo "Publishing the web app to $WEB_OUT"
publish_web
echo "Serving $CONFIG on http://0.0.0.0:$PORT"
# ${PORT_ARGS[@]+...}: an empty array is "unbound" to bash 3.2 (macOS) under set -u.
dotnet run --project src/DCCRailway.Server -- "$CONFIG" ${PORT_ARGS[@]+"${PORT_ARGS[@]}"} --web-root "$WEB_OUT/wwwroot"
