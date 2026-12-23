#!/usr/bin/env bash
# Smoke tests for a built HelloApi container image.
#
# Usage: tests/container/smoke-test.sh IMAGE
#
# Starts containers from IMAGE with a read-only file system, no Linux
# capabilities and no privilege escalation, then checks the API, Production
# behaviour, configuration, start-up failures and shutdown. Every container is
# removed on exit.
#
# Exit codes: 0 if every check passed, 1 if a check failed, 2 if a required
# tool is missing.
#
# Environment variables:
#   DOCKER  Docker CLI to use (default: docker)
#   CURL    curl executable to use (default: curl)

set -euo pipefail

image="${1:?usage: $0 IMAGE}"
docker="${DOCKER:-docker}"
curl_bin="${CURL:-curl}"

for tool in "$docker" "$curl_bin" jq awk tar; do
  if ! command -v "$tool" > /dev/null 2>&1; then
    echo "Missing required tool: $tool" >&2
    exit 2
  fi
done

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

check() {
  local description="$1"
  shift
  if "$@"; then pass "$description"; else fail "$description"; fi
}

show_logs() {
  echo "--- logs for $1 ---" >&2
  "$docker" logs "$1" >&2 || true
  echo "--- end of logs ---" >&2
}

# Container output, with standard output and standard error kept apart.
stdout_of() { "$docker" logs "$1" 2> /dev/null | tr -d '\r'; }
stderr_of() { "$docker" logs "$1" 2>&1 > /dev/null | tr -d '\r'; }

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

# Poll until the container exits, for up to 60 seconds. Prints its exit code, or
# "timeout" if it is still running.
wait_for_exit() {
  local state
  for _ in $(seq 1 120); do
    state="$("$docker" inspect --format '{{.State.Status}} {{.State.ExitCode}}' "$1" | tr -d '\r')"
    if [ "${state%% *}" = exited ]; then
      echo "${state##* }"
      return 0
    fi
    sleep 0.5
  done
  echo timeout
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

is_trace_id() { [[ "$1" =~ ^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$ ]]; }

# The media type of a Content-Type value, without parameters such as charset,
# in lower case.
media_type_of() {
  local value="${1%%;*}"
  value="${value#"${value%%[![:space:]]*}"}"
  value="${value%"${value##*[![:space:]]}"}"
  echo "${value,,}"
}

# Passes if the last response has the status and media type, a body that is
# exactly one JSON value, a traceresponse header in the expected format, and
# the jq filter is true for the body. In the filter, $trace is that header.
expect_json() {
  local description="$1" expected_status="$2" media_type="$3" filter="$4"
  local content_type trace
  content_type="$(header_value content-type)"
  trace="$(header_value traceresponse)"
  if [ "$status" = "$expected_status" ] && [ "$(media_type_of "$content_type")" = "$media_type" ] && is_trace_id "$trace" \
    && jq -e -s --arg trace "$trace" "length == 1 and (.[0] | $filter)" <<< "$body" > /dev/null 2>&1; then
    pass "$description"
  else
    fail "$description (status $status, content type ${content_type:-none}, traceresponse ${trace:-none}, body: ${body:0:200})"
  fi
}

# Passes if the last response has the status, media type and exact text body.
expect_text() {
  local description="$1" expected_status="$2" media_type="$3" expected_body="$4"
  local content_type
  content_type="$(header_value content-type)"
  if [ "$status" = "$expected_status" ] && [ "$(media_type_of "$content_type")" = "$media_type" ] && [ "$body" = "$expected_body" ]; then
    pass "$description"
  else
    fail "$description (status $status, content type ${content_type:-none}, body: ${body:0:200})"
  fi
}

# At least one line, and every line is a JSON object.
all_json() { [ -n "$1" ] && jq -e -s 'length > 0 and all(type == "object")' <<< "$1" > /dev/null 2>&1; }
contains() { grep -qF -- "$2" <<< "$1"; }
lacks() { ! grep -qF -- "$2" <<< "$1"; }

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
expect_json "GET / returns the status contract" 200 application/json \
  '. == {"status":"ok","app":"HelloApi","framework":".NET"}'

request "$url/api/hello"
expect_json "GET /api/hello returns the default greeting" 200 application/json \
  '.message == "Hello from Tommy in Nairobi! 🚀 Powered by .NET 10"'

request "$url/api/hello?name=Zo%C3%AB"
expect_json "GET /api/hello?name=Zoë returns a personalised greeting" 200 application/json \
  '.message == "Hello, Zoë!"'

request "$url/api/hello?name=SmokeTestPrivateName"
expect_json "personalised request succeeds" 200 application/json '.message == "Hello, SmokeTestPrivateName!"'

request "$url/api/hello?name=%20"
# shellcheck disable=SC2016 # $trace is a jq variable.
expect_json "invalid name returns 400 Problem Details with the request's trace ID" 400 application/problem+json \
  '.status == 400 and (.errors.name | length > 0) and .traceId == $trace'

for path in /health/live /health/ready; do
  request "$url$path"
  expect_text "GET $path returns Healthy" 200 text/plain Healthy
done

for path in /swagger /swagger/index.html /openapi/v1.json; do
  request "$url$path"
  check "$path is not available in Production" test "$status" = 404
done

request "$url/does-not-exist"
# shellcheck disable=SC2016 # $trace is a jq variable.
expect_json "unknown route returns 404 Problem Details without internal details" 404 application/problem+json \
  '.status == 404 and (.title | type == "string") and .traceId == $trace
   and (tostring | test("exception|stack trace|   at "; "i") | not)'

logs="$(stdout_of "$main")"
check "every log line is JSON" all_json "$logs"
check "logs report the Production environment" contains "$logs" "Hosting environment: Production"
request_log='select(.Category == "Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware" and .State.Path == "/api/hello" and .State.StatusCode == 200)'
if jq -e "$request_log" <<< "$logs" > /dev/null 2>&1; then
  pass "requests are logged with path and status code"
else fail "requests are logged with path and status code"; fi
check "personalised names are not logged" lacks "$logs" SmokeTestPrivateName

# A second app in the main container's network namespace finds port 8080 in use.
clash="$run_id-port-in-use"
containers+=("$clash")
"$docker" run --detach --name "$clash" --network "container:$main" \
  --read-only --cap-drop ALL --security-opt no-new-privileges "$image" > /dev/null
clash_exit="$(wait_for_exit "$clash")"
check "a port in use stops the app with exit code 1 (got $clash_exit)" test "$clash_exit" = 1
check "a port in use is reported on standard error" contains "$(stderr_of "$clash")" "the HTTP port is already in use"

"$docker" stop --time 10 "$main" > /dev/null
exit_code="$(wait_for_exit "$main")"
if [ "$exit_code" = 0 ] && contains "$(stdout_of "$main")" "Application is shutting down" \
  && [ -z "$(stderr_of "$main")" ]; then
  pass "docker stop shuts the app down cleanly (exit code $exit_code)"
else fail "docker stop shuts the app down cleanly (exit code $exit_code)"; fi

# --- Configuration override ---------------------------------------------------

configured="$run_id-configured"
start_container "$configured" --env "Greeting__DefaultMessage=G'day from the container"
configured_url="$(base_url_of "$configured")"
if wait_until_ready "$configured" "$configured_url"; then
  request "$configured_url/api/hello"
  expect_json "Greeting__DefaultMessage overrides the default greeting" 200 application/json \
    '.message == "G'"'"'day from the container"'
else
  fail "container with a configuration override did not become ready"
  show_logs "$configured"
fi

# --- Start-up failures ----------------------------------------------------------

# Invalid configuration: exit code 1, a JSON Error log and a standard error message.
invalid="$run_id-invalid"
start_container "$invalid" --env "Greeting__DefaultMessage=   "
invalid_exit="$(wait_for_exit "$invalid")"
check "invalid configuration stops the app with exit code 1 (got $invalid_exit)" test "$invalid_exit" = 1
startup_failure='select(.LogLevel == "Error" and .Message == "Hosting failed to start" and (.Exception | contains("OptionsValidationException")))'
invalid_logs="$(stdout_of "$invalid")"
if all_json "$invalid_logs" && jq -e "$startup_failure" <<< "$invalid_logs" > /dev/null 2>&1; then
  pass "invalid configuration is logged as JSON with the validation error"
else fail "invalid configuration is logged as JSON with the validation error"; show_logs "$invalid"; fi
check "invalid configuration is reported on standard error" contains "$(stderr_of "$invalid")" "the GreetingOptions settings are invalid"

# The same failure with Error logs suppressed is still reported on standard error.
quiet="$run_id-quiet"
start_container "$quiet" --env "Greeting__DefaultMessage=   " --env "Logging__LogLevel__Default=Critical"
quiet_exit="$(wait_for_exit "$quiet")"
check "invalid configuration with Error logs suppressed exits with code 1 (got $quiet_exit)" test "$quiet_exit" = 1
check "invalid configuration with Error logs suppressed is reported on standard error" \
  contains "$(stderr_of "$quiet")" "the GreetingOptions settings are invalid"

# An unsupported value is reported by exception type, and the value itself is
# not repeated on standard error.
marker="SmokeTestConfigMarker"
rejected="$run_id-rejected"
start_container "$rejected" --env "Logging__LogLevel__Default=$marker"
rejected_exit="$(wait_for_exit "$rejected")"
rejected_stderr="$(stderr_of "$rejected")"
check "an unsupported log level stops the app with exit code 1 (got $rejected_exit)" test "$rejected_exit" = 1
check "an unsupported log level is reported on standard error" \
  contains "$rejected_stderr" "Exception types: System.InvalidOperationException"
check "a rejected configuration value is not echoed on standard error" lacks "$rejected_stderr" "$marker"

# A malformed appsettings.json fails while the host is being created. The file is
# copied into a created container, so this container's file system is writable.
malformed="$run_id-malformed"
containers+=("$malformed")
"$docker" create --name "$malformed" --cap-drop ALL --security-opt no-new-privileges "$image" > /dev/null
settings_dir="$(mktemp -d)"
printf '{ "Logging": ' > "$settings_dir/appsettings.json"
tar -C "$settings_dir" -cf - appsettings.json | "$docker" cp - "$malformed:/app"
rm -rf "$settings_dir"
"$docker" start "$malformed" > /dev/null
malformed_exit="$(wait_for_exit "$malformed")"
check "malformed appsettings.json stops the app with exit code 1 (got $malformed_exit)" test "$malformed_exit" = 1
check "malformed appsettings.json is reported on standard error" \
  contains "$(stderr_of "$malformed")" "is not valid JSON"

# --- Result -------------------------------------------------------------------

if [ "$failures" -gt 0 ]; then
  show_logs "$main"
  echo "$failures smoke test check(s) failed." >&2
  exit 1
fi
echo "All smoke test checks passed."
