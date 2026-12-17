#!/usr/bin/env bash
# Build ready-to-run packages of dcc and dcc-server (with the web app it serves), with .NET bundled in (the target needs no .NET install).
#   scripts/package.sh            # both: Raspberry Pi (64-bit Pi OS) and Mac (Apple Silicon)
#   scripts/package.sh pi         # just the Pi
#   scripts/package.sh mac        # just the Mac
# Output: dist/dccrailway-<version>-<platform>.tar.gz
# Each program is a folder, not one file: dcc and dcc-server find the command-station plugins
# by scanning their own folder, so the plugin DLLs must sit beside them.
source "$(dirname "$0")/_common.sh"

WHICH="${1:-all}"
case "$WHICH" in
    all) TARGETS="pi mac" ;;
    pi|mac) TARGETS="$WHICH" ;;
    *) echo "usage: scripts/package.sh [pi|mac]"; exit 2 ;;
esac

VERSION="$(date +%Y%m%d)-$(git rev-parse --short HEAD)"
mkdir -p dist

# The web app runs in the browser, so one build suits every platform: publish it once.
echo "== web app"
publish_web

for target in $TARGETS; do
    case "$target" in
        pi)  RID="linux-arm64" ;;
        mac) RID="osx-arm64" ;;
    esac
    NAME="dccrailway-$VERSION-$target"
    OUT="dist/$NAME"
    if [ -e "$OUT" ]; then mv "$OUT" "$OUT.old.$(date +%s)"; fi
    echo "== $NAME ($RID)"
    for app in Cli Server; do
        dir=$([ "$app" = Cli ] && echo dcc || echo dcc-server)
        dotnet publish "src/DCCRailway.$app" -c Release -r "$RID" --self-contained true \
            -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false \
            -o "$OUT/$dir" -v quiet -nologo
    done
    # dcc-server's default web roots are the wwwroot and throttle-wwwroot folders beside it, so the package serves both apps
    # with no option.
    cp -R "$WEB_OUT/wwwroot" "$OUT/dcc-server/wwwroot"
    cp -R "$THROTTLE_OUT/wwwroot" "$OUT/dcc-server/throttle-wwwroot"
    cp -R deploy "$OUT/deploy"
    cp scripts/install.sh "$OUT/install.sh"
    cp THIRD-PARTY-NOTICES.md "$OUT/THIRD-PARTY-NOTICES.md" # the web app's third-party licences
    cp -R samples "$OUT/samples"
    cat > "$OUT/README.txt" <<TXT
DCCRailway $VERSION for $target ($RID)

Install (needs sudo; puts the programs in /usr/local/lib/dccrailway and links
/usr/local/bin/dcc and /usr/local/bin/dcc-server):
    sudo ./install.sh

Or run in place without installing:
    ./dcc/dcc run samples/layout-demo
    ./dcc-server/dcc-server <config-folder>
    ./dcc/dcc connect http://<server>
    web app: open http://<server> in a browser
The server listens on port 80 unless given --port <n> (or "port" in the
folder's railway.json). On Linux, port 80 needs root or CAP_NET_BIND_SERVICE
(the systemd unit in deploy/ grants it); otherwise choose another port.

Running the server at boot: see deploy/ and the "Deploy" section of the project README.
Copy samples/layout-demo before trying edits: edits save to disk.
Third-party licences for the web app: THIRD-PARTY-NOTICES.md.
TXT
    tar -C dist -czf "dist/$NAME.tar.gz" "$NAME"
    echo "   -> dist/$NAME.tar.gz ($(du -h "dist/$NAME.tar.gz" | cut -f1))"
done
