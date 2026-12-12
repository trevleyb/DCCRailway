#!/usr/bin/env bash
# Installs this package: run from inside the unpacked folder with  sudo ./install.sh
# Puts the programs in /usr/local/lib/dccrailway and links them from /usr/local/bin.
# Re-running replaces an earlier install (your config folders are never touched).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
PREFIX="${PREFIX:-/usr/local}"
LIB="$PREFIX/lib/dccrailway"

if [ ! -x "$HERE/dcc/dcc" ] || [ ! -x "$HERE/dcc-server/dcc-server" ]; then
    echo "run this from inside the unpacked package folder"; exit 1
fi
if ! mkdir -p "$LIB" "$PREFIX/bin" 2>/dev/null || [ ! -w "$LIB" ] || [ ! -w "$PREFIX/bin" ]; then
    echo "needs to write to $PREFIX: run  sudo ./install.sh"; exit 1
fi
for app in dcc dcc-server; do
    if [ -d "$LIB/$app" ]; then mv "$LIB/$app" "$LIB/$app.old.$(date +%s)"; fi
    cp -R "$HERE/$app" "$LIB/$app"
    ln -sf "$LIB/$app/$app" "$PREFIX/bin/$app"
done
cp -R "$HERE/deploy" "$LIB/"

# macOS: clear the download quarantine so Gatekeeper doesn't block the unsigned programs.
if [ "$(uname)" = Darwin ]; then xattr -dr com.apple.quarantine "$LIB" 2>/dev/null || true; fi

echo "Installed to $LIB"
echo "  $PREFIX/bin/dcc         -> $LIB/dcc/dcc"
echo "  $PREFIX/bin/dcc-server  -> $LIB/dcc-server/dcc-server"
echo "Older copies (if any) were moved aside as *.old.* in $LIB; delete them when happy."
echo "To run the server at boot, see $LIB/deploy/."
