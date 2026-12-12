#!/usr/bin/env bash
# Throw away the demo layout copy and make a fresh one from the sample.
#   scripts/reset-demo.sh
source "$(dirname "$0")/_common.sh"
if [ -d "$DEMO_COPY" ]; then
    mv "$DEMO_COPY" "$DEMO_COPY.old.$(date +%s)"
    echo "Moved the old copy aside to $DEMO_COPY.old.*"
fi
ensure_demo_copy
