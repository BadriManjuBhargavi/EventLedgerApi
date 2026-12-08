#!/usr/bin/env bash
# Runs the full automation suite inside Docker (Linux / macOS / Git Bash).
set -uo pipefail
cd "$(dirname "$0")"
docker compose -f docker-compose.yml -f docker-compose.tests.yml up --build --abort-on-container-exit --exit-code-from automation
code=$?
docker compose -f docker-compose.yml -f docker-compose.tests.yml down
echo "TRX results: artifacts/test-results/automation.trx"
exit $code
