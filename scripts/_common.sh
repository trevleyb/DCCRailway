# Shared by the helper scripts. Not meant to be run on its own.
set -euo pipefail

# Repo root = the folder above this script, wherever you run it from.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

# Where the throw-away copy of the sample layout lives (live edits save to disk,
# so the scripts never point at the sample in the repo itself).
DEMO_SRC="$ROOT/samples/layout-demo"
DEMO_COPY="${DCC_DEMO_COPY:-/tmp/dcc-layout-try}"

# Make the demo copy if it doesn't exist yet.
ensure_demo_copy() {
    if [ ! -d "$DEMO_COPY" ]; then
        cp -R "$DEMO_SRC" "$DEMO_COPY"
        echo "Made a fresh copy of the demo layout at $DEMO_COPY"
    fi
}

# Where the published web app goes (ignored by git, like the rest of /publish/). dcc-server serves its wwwroot.
WEB_OUT="$ROOT/publish/web"

# Publish the web app (Blazor WebAssembly) to $WEB_OUT, or to the folder given.
publish_web() {
    local out="${1:-$WEB_OUT}"
    dotnet publish src/DCCRailway.Web.Wasm -c Release -o "$out" -v quiet -nologo
}
