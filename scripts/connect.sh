#!/usr/bin/env bash
# Open the dcc prompt against a running server (dcc connect).
#   scripts/connect.sh                       # http://localhost:5000
#   scripts/connect.sh http://pi.local:5000  # another machine
# If the server needs a token, set DCC_TOKEN the same way, e.g.  DCC_TOKEN=secret scripts/connect.sh
source "$(dirname "$0")/_common.sh"
URL="${1:-http://localhost:5000}"
dotnet run --project src/DCCRailway.Cli -- connect "$URL"
