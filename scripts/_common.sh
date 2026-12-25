# Shared by test.sh and package.sh. Not meant to be run on its own. (Running the railway: the launcher, src/DCCRailway.Launcher.)
set -euo pipefail

# Repo root = the folder above this script, wherever you run it from.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

# Where the published web app goes (ignored by git, like the rest of /publish/). dcc-server serves its wwwroot on both ports:
# the whole app on the main port, its driver page (/drive) on the throttle port.
WEB_OUT="$ROOT/publish/web"

# Publish the web app (Blazor WebAssembly) to $WEB_OUT, emptied first so no stale fingerprinted files are left to be served.
# The emptying refuses anything but that exact folder inside this repository.
publish_web() {
    if [ ! -f "$ROOT/DCCRailway.sln" ] || [ "$WEB_OUT" != "$ROOT/publish/web" ]; then
        echo "publish_web: refusing to empty '$WEB_OUT' (only $ROOT/publish/web)" >&2
        return 1
    fi
    if [ -d "$WEB_OUT" ]; then find "$WEB_OUT" -mindepth 1 -delete; fi
    dotnet publish src/DCCRailway.Web.Wasm -c Release -o "$WEB_OUT" -v quiet -nologo
}
