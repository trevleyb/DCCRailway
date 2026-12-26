#!/usr/bin/env bash
# Build ready-to-run packages of dcc and dcc-server (with the web app it serves), with .NET bundled in (the target needs no .NET install).
#   scripts/package.sh            # all three: Raspberry Pi (64-bit Pi OS), Mac (Apple Silicon) and Windows (x64)
#   scripts/package.sh pi         # just the Pi
#   scripts/package.sh mac        # just the Mac: with DCCRailway.app, the launcher, to double-click
#   scripts/package.sh win        # just Windows: with dcc-launch.exe, the launcher, to double-click
# Output: dist/dccrailway-<version>-<platform>.tar.gz (.zip for Windows)
# Each program is a folder, not one file: dcc and dcc-server find the command-station plugins
# by scanning their own folder, so the plugin DLLs must sit beside them.
source "$(dirname "$0")/_common.sh"

WHICH="${1:-all}"
case "$WHICH" in
    all) TARGETS="pi mac win" ;;
    pi|mac|win) TARGETS="$WHICH" ;;
    *) echo "usage: scripts/package.sh [pi|mac|win]"; exit 2 ;;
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
        win) RID="win-x64" ;;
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
    # dcc-server's default web root is the wwwroot folder beside it, served on both ports, so the package needs no option.
    cp -R "$WEB_OUT/wwwroot" "$OUT/dcc-server/wwwroot"
    cp -R deploy "$OUT/deploy"
    cp scripts/install.sh "$OUT/install.sh"
    cp THIRD-PARTY-NOTICES.md "$OUT/THIRD-PARTY-NOTICES.md" # the web app's third-party licences
    cp -R samples "$OUT/samples"
    case "$target" in
        mac) LAUNCHER="Double-click DCCRailway.app (drag it to Applications first, if you like). It checks
everything, asks for a layout, starts the server and opens the web app; it stays in
the menu bar while the server runs. On the command line: DCCRailway.app/Contents/MacOS/dcc-launch help
" ;;
        win) LAUNCHER="Double-click dcc-launch.exe. It checks everything, asks for a layout, starts the
server and opens the web app; it stays in the tray while the server runs. In a terminal:
dcc-launch help
" ;;
        *) LAUNCHER="" ;;
    esac
    cat > "$OUT/README.txt" <<TXT
DCCRailway $VERSION for $target ($RID)

$LAUNCHER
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
    # The launcher: a window to check, start and stop the server (see the README's "The launcher").
    case "$target" in
        mac)
            APP="$OUT/DCCRailway.app"
            dotnet publish src/DCCRailway.Launcher -c Release -r "$RID" --self-contained true -p:DebugType=None -p:DebugSymbols=false \
                -o "$APP/Contents/MacOS" -v quiet -nologo
            mkdir -p "$APP/Contents/Resources"
            cp src/DCCRailway.Launcher/Assets/DCCRailway.icns "$APP/Contents/Resources/"
            # The app carries its own server, prompt and samples, so it runs wherever it is put (Applications, the Desktop).
            cp -R "$OUT/dcc-server" "$OUT/dcc" "$OUT/samples" "$APP/Contents/Resources/"
            sed "s/@VERSION@/$VERSION/" src/DCCRailway.Launcher/Packaging/Info.plist > "$APP/Contents/Info.plist"
            cp launch.sh launch.command "$OUT/" # they run the app beside them; no build in a package
            ;;
        win)
            dotnet publish src/DCCRailway.Launcher -c Release -r "$RID" --self-contained true -p:PublishSingleFile=true \
                -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o "$OUT" -v quiet -nologo
            rm -f "$OUT/install.sh" # Windows has no use for it
            cp launcher.bat "$OUT/" # it runs dcc-launch.exe beside it; no build in a package
            ;;
    esac
    if [ "$target" = win ]; then
        (cd dist && rm -f "$NAME.zip" && zip -qr "$NAME.zip" "$NAME")
        echo "   -> dist/$NAME.zip ($(du -h "dist/$NAME.zip" | cut -f1))"
        continue
    fi
    tar -C dist -czf "dist/$NAME.tar.gz" "$NAME"
    echo "   -> dist/$NAME.tar.gz ($(du -h "dist/$NAME.tar.gz" | cut -f1))"
done
