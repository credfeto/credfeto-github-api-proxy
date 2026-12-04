#!/bin/sh
# Startup tests run in the Dockerfile's tester stage against the published server binary.
#
# Each test confirms the server exits (or starts) as expected for a given credentials setup.
# Any failure makes this script exit non-zero, which fails the Docker build.
#
# Exit-code contract (the CredentialsError values in src/Credfeto.GitHub.Api.Proxy.Policy):
#   1  - CREDENTIALS_FILE not set
#   2  - credentials file is unreadable
#   3  - credentials file is not valid JSON
#   4  - credentials file is empty or structurally invalid
#   5  - a proxyToken matches a real githubPat in the file
#
# Usage: test-startup.sh <server-binary> [<passed-marker-file>]
# Run it as a non-root user: root ignores file permissions, so the unreadable-file case would not fail.

set -eu

if [ "$#" -lt 1 ]; then
  echo "Usage: $0 <server-binary> [<passed-marker-file>]" >&2
  exit 1
fi

SERVER="$1"
PASSED_MARKER="${2:-}"
WORK_DIR="$(mktemp -d)"
SUCCESS_PORT=3099
STARTUP_MAX_POLLS=20
STARTUP_POLL_INTERVAL=0.5

PASS=0
FAIL=0

# assert_exits_with <label> <expected-exit-code> <command...>
# Runs the server and checks that it exits with the given code.
assert_exits_with() {
  label="$1"
  expected_code="$2"
  shift 2
  printf "  Testing: %s ... " "$label"
  actual_code=0
  timeout 10 "$@" >"$WORK_DIR/output.log" 2>&1 || actual_code=$?
  if [ "$actual_code" -eq "$expected_code" ]; then
    echo "PASS (exit $actual_code)"
    PASS=$((PASS + 1))
  else
    echo "FAIL (expected exit $expected_code, got $actual_code)"
    echo "  -- captured output --"
    cat "$WORK_DIR/output.log" || true
    FAIL=$((FAIL + 1))
  fi
}

# assert_starts_ok <label> <command...>
# Runs the server in the background, waits for its /ping endpoint to answer, then stops it.
assert_starts_ok() {
  label="$1"
  shift
  printf "  Testing: %s ... " "$label"
  log="$WORK_DIR/startup.log"

  "$@" >"$log" 2>&1 &
  app_pid=$!
  found=0
  i=0
  while [ "$i" -lt "$STARTUP_MAX_POLLS" ]; do
    sleep "$STARTUP_POLL_INTERVAL"
    if "$SERVER" --health-check "http://127.0.0.1:$SUCCESS_PORT/ping" >/dev/null 2>&1; then
      found=1
      break
    fi
    # Stop waiting if the server has already exited
    if ! kill -0 "$app_pid" 2>/dev/null; then
      break
    fi
    i=$((i + 1))
  done

  kill "$app_pid" 2>/dev/null || true
  wait "$app_pid" 2>/dev/null || true

  if [ "$found" -eq 1 ]; then
    echo "PASS"
    PASS=$((PASS + 1))
  else
    echo "FAIL (/ping did not answer)"
    echo "  -- captured output --"
    cat "$log" || true
    FAIL=$((FAIL + 1))
  fi
}

echo "=== Startup tests ==="
echo ""
echo "--- Failure cases (server should NOT start) ---"

assert_exits_with \
  "No CREDENTIALS_FILE env var" 1 \
  env -u CREDENTIALS_FILE "$SERVER"

assert_exits_with \
  "Credentials file does not exist" 2 \
  env CREDENTIALS_FILE="$WORK_DIR/no-such-file.json" "$SERVER"

printf '[]' >"$WORK_DIR/unreadable.json"
chmod 000 "$WORK_DIR/unreadable.json"
assert_exits_with \
  "Credentials file exists but is not readable" 2 \
  env CREDENTIALS_FILE="$WORK_DIR/unreadable.json" "$SERVER"

printf 'not valid json{{' >"$WORK_DIR/invalid-json.json"
assert_exits_with \
  "Credentials file contains invalid JSON" 3 \
  env CREDENTIALS_FILE="$WORK_DIR/invalid-json.json" "$SERVER"

printf '[]' >"$WORK_DIR/empty.json"
assert_exits_with \
  "Credentials file is an empty array" 4 \
  env CREDENTIALS_FILE="$WORK_DIR/empty.json" "$SERVER"

printf '[{"proxyToken":"same-token-abc","githubPat":"same-token-abc"}]' >"$WORK_DIR/collision.json"
assert_exits_with \
  "proxyToken matches githubPat" 5 \
  env CREDENTIALS_FILE="$WORK_DIR/collision.json" "$SERVER"

echo ""
echo "--- Success case (server SHOULD start) ---"

printf '[{"proxyToken":"fake-proxy-token-abc123","githubPat":"ghp_realValidToken456xyz"}]' >"$WORK_DIR/valid.json"
assert_starts_ok \
  "Valid credentials file" \
  env CREDENTIALS_FILE="$WORK_DIR/valid.json" PORT="$SUCCESS_PORT" "$SERVER"

echo ""
echo "=== Results: $PASS passed, $FAIL failed ==="

chmod 600 "$WORK_DIR/unreadable.json"
rm -rf "$WORK_DIR"

if [ "$FAIL" -gt 0 ]; then
  exit 1
fi

if [ -n "$PASSED_MARKER" ]; then
  : >"$PASSED_MARKER"
fi
