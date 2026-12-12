#!/usr/bin/env bash
# Build and run every test.
#   scripts/test.sh
source "$(dirname "$0")/_common.sh"
dotnet test DCCRailway.sln
