# Shared by the helper scripts. Not meant to be run on its own.
set -euo pipefail

# Repo root = the folder above this script, wherever you run it from.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

# Where the throw-away copy of the sample layout lives (live edits save to disk,
# so the scripts never point at the sample in the repo itself).
DEMO_SRC="$ROOT/samples/layout-demo"
DEMO_COPY="${DCC_DEMO_COPY:-/tmp/dcc-layout-try}"

# Make the demo copy if it doesn't exist yet, or if it has lost its layout
# (macOS clears old files out of /tmp, which can leave an empty folder behind).
# A folder without railway.json is moved aside, never deleted.
ensure_demo_copy() {
    if [ -d "$DEMO_COPY" ] && [ ! -f "$DEMO_COPY/railway.json" ]; then
        local aside="$DEMO_COPY.empty.$(date +%s)"
        mv "$DEMO_COPY" "$aside"
        echo "The demo copy at $DEMO_COPY had no railway.json; moved it aside to $aside"
    fi
    if [ ! -d "$DEMO_COPY" ]; then
        cp -R "$DEMO_SRC" "$DEMO_COPY"
        echo "Made a fresh copy of the demo layout at $DEMO_COPY"
    fi
}

# Print the top-level "port" (a plain number) of the railway.json given, or nothing if it has none or the file is
# missing; never fails. It follows the JSON's nesting, so a "port" inside a connection (or in a // comment or a string)
# is not taken for the server's; the value may be on the line after the key.
config_port() {
    [ -f "$1" ] || return 0
    awk '
        BEGIN { depth = 0; instr = 0; esc = 0; afterkey = 0; want = 0; num = "" }
        {
            line = $0; n = length(line)
            for (i = 1; i <= n; i++) {
                c = substr(line, i, 1)
                if (instr) {
                    if (esc) { esc = 0; str = str c }
                    else if (c == "\\") esc = 1
                    else if (c == "\"") { instr = 0; afterkey = (depth == 1 && str == "port") }
                    else str = str c
                    continue
                }
                if (c == " " || c == "\t" || c == "\r") { if (want && num != "") { print num; exit } continue }
                if (want) {
                    if (c ~ /[0-9]/) { num = num c; continue }
                    if (num != "") { print num; exit }
                    want = 0
                }
                if (c == "/" && substr(line, i + 1, 1) == "/") break
                if (c == ":" && afterkey) { afterkey = 0; want = 1; continue }
                afterkey = 0
                if (c == "\"") { instr = 1; str = "" }
                else if (c == "{" || c == "[") depth++
                else if (c == "}" || c == "]") depth--
            }
            if (want && num != "") { print num; exit }
        }
    ' "$1"
}

# Where the published web app and throttle app go (ignored by git, like the rest of /publish/). dcc-server serves each one's
# wwwroot: the web app on the main port, the throttle app on the throttle port.
WEB_OUT="$ROOT/publish/web"
THROTTLE_OUT="$ROOT/publish/throttle"

# Publish the web app and the throttle app (Blazor WebAssembly) to $WEB_OUT and $THROTTLE_OUT, each emptied first so no stale
# fingerprinted files are left to be served. The emptying refuses anything but those exact folders inside this repository.
publish_web() {
    if [ ! -f "$ROOT/DCCRailway.sln" ] || [ "$WEB_OUT" != "$ROOT/publish/web" ] || [ "$THROTTLE_OUT" != "$ROOT/publish/throttle" ]; then
        echo "publish_web: refusing to empty '$WEB_OUT' or '$THROTTLE_OUT' (only $ROOT/publish/web and $ROOT/publish/throttle)" >&2
        return 1
    fi
    if [ -d "$WEB_OUT" ]; then find "$WEB_OUT" -mindepth 1 -delete; fi
    if [ -d "$THROTTLE_OUT" ]; then find "$THROTTLE_OUT" -mindepth 1 -delete; fi
    dotnet publish src/DCCRailway.Web.Wasm -c Release -o "$WEB_OUT" -v quiet -nologo
    dotnet publish src/DCCRailway.Throttle.Wasm -c Release -o "$THROTTLE_OUT" -v quiet -nologo
}
