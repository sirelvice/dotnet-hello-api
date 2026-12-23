#!/usr/bin/env bash
# Smoke tests for a built HelloApi container image.
#
# Usage: tests/container/smoke-test.sh IMAGE
#
# Starts containers from IMAGE with a read-only file system, no Linux
# capabilities and no privilege escalation, then checks the API, Production
# behaviour, configuration and shutdown. Every container is removed on exit.
#
# Environment variables:
#   DOCKER  Docker CLI to use (default: docker)
#   CURL    curl executable to use (default: curl)

set -euo pipefail

image="${1:?usage: $0 IMAGE}"
docker="${DOCKER:-docker}"
curl_bin="${CURL:-curl}"
run_id="hello-api-smoke-$$"
containers=()
failures=0
body=""
headers=""
status=""

cleanup() {
  for container in "${containers[@]}"; do
    "$docker" rm --force "$container" > /dev/null 2>&1 || true
  done
}
trap cleanup EXIT

pass() { echo "PASS: $*"; }

fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

show_logs() {
  echo "--- logs for $1 ---" >&2
  "$docker" logs "$1" >&2 || true
  echo "--- end of logs ---" >&2
}

# Start a detached container with a random host port. Extra arguments go to docker run.
start_container() {
  local name="$1"
  shift
  containers+=("$name")
  "$docker" run --detach --name "$name" \
    --read-only --cap-drop ALL --security-opt no-new-privileges \
    --publish 127.0.0.1::8080 "$@" "$image" > /dev/null
}

base_url_of() {
  local address
  address="$("$docker" port "$1" 8080/tcp | head -n 1 | tr -d '\r')"
  echo "http://${address}"
}

# Poll until the container reports ready, with a bounded number of attempts.
wait_until_ready() {
  local name="$1" url="$2"
  for _ in $(seq 1 60); do
    if "$curl_bin" --silent --fail --max-time 2 "$url/health/ready" > /dev/null 2>&1; then
      return 0
    fi
    if [ "$("$docker" inspect --format '{{.State.Running}}' "$name" | tr -d '\r')" != "true" ]; then
      echo "Container $name stopped before it was ready." >&2
      return 1
    fi
    sleep 0.5
  done
  echo "Container $name was not ready after 60 attempts." >&2
  return 1
}

# Send a GET request and store the status, headers and body.
request() {
  local response
  response="$("$curl_bin" --silent --show-error --max-time 5 --include "$1" | tr -d '\r')"
  headers="${response%%$'\n\n'*}"
  body="${response#*$'\n\n'}"
  status="$(head -n 1 <<< "$headers" | cut -d ' ' -f 2)"
}

header_value() {
  grep -i "^$1:" <<< "$headers" | head -n 1 | cut -d ' ' -f 2- || true
}

status_is() { [ "$status" = "$1" ]; }
json_is() { jq -e "$1" <<< "$body" > /dev/null 2>&1; }
content_type_is() { [[ "$(header_value content-type)" == "$1"* ]]; }

check() {
  local description="$1"
  shift
  if "$@"; then pass "$description"; else fail "$description (status $status, body: ${body:0:200})"; fi
}

# --- Main container -----------------------------------------------------------

main="$run_id-main"
start_container "$main"
url="$(base_url_of "$main")"
if wait_until_ready "$main" "$url"; then pass "container starts and reports ready"; else show_logs "$main"; exit 1; fi

user="$("$docker" inspect --format '{{.Config.User}}' "$main" | tr -d '\r')"
uid="$("$docker" top "$main" -o pid,uid | tail -n +2 | head -n 1 | awk '{print $2}' | tr -d '\r')"
check "image user is set and is not root ($user)" test -n "$user" -a "$user" != 0 -a "$user" != root
check "process runs as a non-root UID ($uid)" test -n "$uid" -a "$uid" != 0 -a "$uid" != root

request "$url/"
if status_is 200 && json_is '. == {"status":"ok","app":"HelloApi","framework":".NET"}'; then
  pass "GET / returns the status contract"
else fail "GET / returns the status contract"; fi

request "$url/api/hello"
if status_is 200 && json_is '.message == "Hello from Tommy in Nairobi! 🚀 Powered by .NET 10"'; then
  pass "GET /api/hello returns the default greeting"
else fail "GET /api/hello returns the default greeting"; fi
trace_pattern='^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$'
if [[ "$(header_value traceresponse)" =~ $trace_pattern ]]; then
  pass "responses include a traceresponse header"
else fail "responses include a traceresponse header"; fi

request "$url/api/hello?name=Zo%C3%AB"
if status_is 200 && json_is '.message == "Hello, Zoë!"'; then
  pass "GET /api/hello?name=Zoë returns a personalised greeting"
else fail "GET /api/hello?name=Zoë returns a personalised greeting"; fi

request "$url/api/hello?name=SmokeTestPrivateName"
check "personalised request succeeds" status_is 200

request "$url/api/hello?name=%20"
if status_is 400 && content_type_is application/problem+json && json_is '.errors.name | length > 0'; then
  pass "invalid name returns 400 validation Problem Details"
else fail "invalid name returns 400 validation Problem Details"; fi
check "Problem Details traceId matches traceresponse" json_is ".traceId == \"$(header_value traceresponse)\""

for path in /health/live /health/ready; do
  request "$url$path"
  if status_is 200 && [ "$body" = Healthy ]; then pass "GET $path returns Healthy"; else fail "GET $path returns Healthy"; fi
done

for path in /swagger /swagger/index.html /openapi/v1.json; do
  request "$url$path"
  check "$path is not available in Production" status_is 404
done

request "$url/does-not-exist"
if status_is 404 && content_type_is application/problem+json && ! grep -qiE 'exception|stack|   at ' <<< "$body"; then
  pass "unknown route returns 404 Problem Details without internal details"
else fail "unknown route returns 404 Problem Details without internal details"; fi

logs="$("$docker" logs "$main" 2>&1 | tr -d '\r')"
if jq -e . <<< "$logs" > /dev/null 2>&1; then pass "every log line is JSON"; else fail "every log line is JSON"; fi
if grep -q "Hosting environment: Production" <<< "$logs"; then
  pass "logs report the Production environment"
else fail "logs report the Production environment"; fi
request_log='select(.Category == "Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware" and .State.Path == "/api/hello" and .State.StatusCode == 200)'
if jq -e "$request_log" <<< "$logs" > /dev/null; then
  pass "requests are logged with path and status code"
else fail "requests are logged with path and status code"; fi
if ! grep -q SmokeTestPrivateName <<< "$logs"; then
  pass "personalised names are not logged"
else fail "personalised names are not logged"; fi

"$docker" stop --time 10 "$main" > /dev/null
exit_code="$("$docker" inspect --format '{{.State.ExitCode}}' "$main" | tr -d '\r')"
if [ "$exit_code" = 0 ] && grep -q "Application is shutting down" <<< "$("$docker" logs "$main" 2>&1)"; then
  pass "docker stop shuts the app down cleanly (exit code $exit_code)"
else fail "docker stop shuts the app down cleanly (exit code $exit_code)"; fi

# --- Configuration override ---------------------------------------------------

configured="$run_id-configured"
start_container "$configured" --env "Greeting__DefaultMessage=G'day from the container"
configured_url="$(base_url_of "$configured")"
if wait_until_ready "$configured" "$configured_url"; then
  request "$configured_url/api/hello"
  check "Greeting__DefaultMessage overrides the default greeting" json_is '.message == "G'"'"'day from the container"'
else
  fail "container with a configuration override did not become ready"
  show_logs "$configured"
fi

# --- Invalid configuration ----------------------------------------------------

invalid="$run_id-invalid"
start_container "$invalid" --env "Greeting__DefaultMessage=   "
invalid_exit="$(timeout 60 "$docker" wait "$invalid" | tr -d '\r' || echo timeout)"
if [ "$invalid_exit" = 1 ]; then
  pass "invalid configuration stops the container with exit code 1"
else fail "invalid configuration stops the container with exit code 1 (got $invalid_exit)"; fi
invalid_logs="$("$docker" logs "$invalid" 2>&1 | tr -d '\r')"
startup_failure='select(.LogLevel == "Error" and .Message == "Hosting failed to start" and (.Exception | contains("OptionsValidationException")))'
if jq -e . <<< "$invalid_logs" > /dev/null 2>&1 && jq -e "$startup_failure" <<< "$invalid_logs" > /dev/null; then
  pass "start-up failure is logged as JSON with the validation error"
else
  fail "start-up failure is logged as JSON with the validation error"
  show_logs "$invalid"
fi

# --- Result -------------------------------------------------------------------

if [ "$failures" -gt 0 ]; then
  show_logs "$main"
  echo "$failures smoke test check(s) failed." >&2
  exit 1
fi
echo "All smoke test checks passed."
