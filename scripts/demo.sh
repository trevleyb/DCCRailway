#!/usr/bin/env bash
# One step to try the web app on the simulator: no hardware, no setup.
# Finds the .NET SDK, makes a copy of the demo layout (two simulated connections), publishes the web app, starts
# dcc-server on a free port and opens the browser when it answers. Stop it with Ctrl-C.
#   scripts/demo.sh              # carry on with the demo copy you have (your edits kept)
#   scripts/demo.sh --fresh      # throw the old copy away first (it is moved aside, not deleted)
#   scripts/demo.sh --port 9000  # a port of your own (default: 8080, or the next free one)
#   scripts/demo.sh --no-open    # do not open the browser
# Token: set DCC_TOKEN first to require one, e.g.  DCC_TOKEN=secret scripts/demo.sh
source "$(dirname "$0")/_common.sh"

FRESH=0
OPEN=1
PORT=""
while [ $# -gt 0 ]; do
    case "$1" in
        --fresh)   FRESH=1 ;;
        --no-open) OPEN=0 ;;
        --port)    [ $# -ge 2 ] || { echo "--port needs a number" >&2; exit 2; }; PORT="$2"; shift ;;
        -h|--help) sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *)         echo "unknown option $1 (try --help)" >&2; exit 2 ;;
    esac
    shift
done

# The .NET 11 SDK: on the PATH, else the usual per-user install at ~/.dotnet.
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
    export PATH="$HOME/.dotnet:$PATH"
fi
if ! command -v dotnet >/dev/null 2>&1; then
    echo "The .NET SDK was not found. Install .NET 11 (https://dotnet.microsoft.com/download) and try again." >&2
    exit 1
fi

port_in_use() { (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null; }

# The server also opens the throttle port, the next one up: both must be free.
if [ -n "$PORT" ]; then
    for p in "$PORT" "$((PORT + 1))"; do
        if port_in_use "$p"; then echo "Port $p is already in use; pick another with --port <n> (the throttle port is the one after it)." >&2; exit 1; fi
    done
else
    PORT=8080
    while port_in_use "$PORT" || port_in_use "$((PORT + 1))"; do PORT=$((PORT + 1)); done
fi

if [ "$FRESH" = 1 ]; then
    "$ROOT/scripts/reset-demo.sh"
else
    ensure_demo_copy
fi

URL="http://localhost:$PORT/"

# Open the browser once the server answers (the publish and the first build can take a minute).
if [ "$OPEN" = 1 ]; then
    (
        for _ in $(seq 1 300); do
            if curl -fsS -o /dev/null "${URL}api/auth" 2>/dev/null; then
                if command -v open >/dev/null 2>&1; then open "$URL"
                elif command -v xdg-open >/dev/null 2>&1; then xdg-open "$URL" >/dev/null 2>&1
                fi
                exit 0
            fi
            sleep 1
        done
    ) &
    OPENER=$!
    trap 'kill "$OPENER" 2>/dev/null || true' EXIT
fi

echo
echo "  The demo layout:  $DEMO_COPY  (edits made in the browser are saved here)"
echo "  The web app:      $URL"
echo "  The throttle app: http://localhost:$((PORT + 1))/   (on the throttle port: driving only, no editing; on a phone, add it to the home screen)"
echo "  A dcc prompt:     scripts/connect.sh http://localhost:$PORT   (in another terminal)"
echo "  Stop:             Ctrl-C"
echo

"$ROOT/scripts/server.sh" "$DEMO_COPY" "$PORT"
