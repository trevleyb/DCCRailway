#!/usr/bin/env bash
# Checks config_port (scripts/_common.sh), the read scripts/server.sh uses for railway.json's "port".
# Run by scripts/test.sh; no build or browser needed. Exits non-zero if any case fails.
source "$(dirname "$0")/_common.sh"

DIR="$(mktemp -d "${TMPDIR:-/tmp}/dcc-port-check.XXXXXX")"
trap 'rm -f "$DIR"/railway.json; rmdir "$DIR"' EXIT
FAILED=0

# expect <case name> <expected port, empty for none> <railway.json contents>
expect() {
    printf '%s' "$3" > "$DIR/railway.json"
    local got
    got="$(config_port "$DIR/railway.json")"
    if [ "$got" = "$2" ]; then
        echo "ok   config_port: $1"
    else
        echo "FAIL config_port: $1 (expected '$2', got '$got')"
        FAILED=1
    fi
}

expect "no port" "" '// The demo header.
{
  "version": 1,
  "routeStepMs": 400
}'
expect "a port" "5080" '{
  "version": 1,
  "port": 5080
}'
expect "a one-line file" "8080" '{ "version": 1, "port": 8080, "routeStepMs": 400 }'
expect "a nested port before the top-level one" "9000" '{
  "connections": [ { "name": "Main", "port": 1234, "settings": { "port": 4321 } } ],
  "port": 9000
}'
expect "only a nested port" "" '{ "connections": [ { "name": "Main", "port": 1234 } ] }'
expect "a port in a comment or a string" "7000" '// "port": 1111
{ "name": "a \"port\": 2222 {", "port": 7000 }'
expect "the value on the next line" "6000" '{ "port":
  6000 }'

rm -f "$DIR/railway.json"
if config_port "$DIR/railway.json" > /dev/null && [ -z "$(config_port "$DIR/railway.json")" ]; then
    echo "ok   config_port: no railway.json"
else
    echo "FAIL config_port: no railway.json (should print nothing and succeed)"
    FAILED=1
fi

exit "$FAILED"
