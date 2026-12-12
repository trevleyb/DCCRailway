#!/usr/bin/env bash
# Run the railway on this machine with the dcc prompt (dcc run).
#   scripts/run-local.sh              # uses a copy of the demo layout
#   scripts/run-local.sh <config>     # a config file or folder of your own
source "$(dirname "$0")/_common.sh"
if [ -n "${1:-}" ]; then
    CONFIG="$1"
else
    ensure_demo_copy
    CONFIG="$DEMO_COPY"
fi
dotnet run --project src/DCCRailway.Cli -- run "$CONFIG"
