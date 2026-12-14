#!/usr/bin/env bash
# Build and run every test.
#   scripts/test.sh          # every test but the end-to-end ones (no browser needed), and the scripts' own check
#   scripts/test.sh --e2e    # only the end-to-end tests: the web app in Google Chrome against a real dcc-server
# The end-to-end tests are the E2E category (test/DCCRailway.Web.E2E); the default run filters that category out.
# --e2e sets DCC_E2E=1; without it the E2E fixture ignores itself, so a bare dotnet test of the solution needs no browser.
# They use the installed Google Chrome; set DCC_E2E_BROWSER_CHANNEL to use another Playwright channel (such as msedge).
source "$(dirname "$0")/_common.sh"
case "${1:-}" in
    "")    "$ROOT/scripts/check-config-port.sh" && dotnet test DCCRailway.sln --filter "TestCategory!=E2E" ;;
    --e2e) DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E ;;
    *)     echo "usage: scripts/test.sh [--e2e]" >&2; exit 2 ;;
esac
