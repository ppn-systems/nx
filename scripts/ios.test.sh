#!/usr/bin/env bash
# Tests scripts/ios.sh with a stand-in for xcrun: no Mac and no simulator is needed. Needs bash and python3.
# shellcheck disable=SC2015  # "a && pass || fail" is meant: pass cannot fail
set -uo pipefail

SRC="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(mktemp -d)" || exit 1
alive=""
trap '[ -z "$alive" ] || kill "$alive" 2> /dev/null; rm -rf "${ROOT:?}"' EXIT
failures=0

mkdir -p "$ROOT/bin" "$ROOT/repo/scripts" "$ROOT/repo/brands/sto" "$ROOT/App.app"
cp "$SRC/ios.sh" "$ROOT/repo/scripts/"
echo '<Project />' > "$ROOT/repo/brands/sto/brand.props"
cat > "$ROOT/App.app/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>example.invalid.chat</string>
  <key>CFBundleExecutable</key><string>Chat</string>
</dict></plist>
PLIST

# The stand-in: logs every call. "launch" names the process $PID and, with CRASH=1, leaves a crash report.
cat > "$ROOT/bin/xcrun" <<'XCRUN'
#!/usr/bin/env bash
echo "$*" >> "$LOG"
case "$2" in
  list) cat "$LIST" ;;
  launch)
    if [ "${CRASH:-}" = 1 ]; then
      mkdir -p "$HOME/Library/Logs/DiagnosticReports"
      printf 'head of the report\nthe end of the report\n' > "$HOME/Library/Logs/DiagnosticReports/Chat-2026-01-01.ips"
    fi
    echo "$4: $PID"
    ;;
  io) echo picture > "${@: -1}" ;;
esac
XCRUN
chmod +x "$ROOT/bin/xcrun"

# The phone to choose is the first available iPhone of the newest iOS: not the tablet, the unavailable phone, the watch or
# the phone of an older iOS, and whatever the phone is called.
cat > "$ROOT/list.json" <<'JSON'
{"devices": {
  "com.apple.CoreSimulator.SimRuntime.iOS-9-3": [
    {"udid": "OLD", "name": "Older", "isAvailable": true, "deviceTypeIdentifier": "com.apple.CoreSimulator.SimDeviceType.iPhone-6"}],
  "com.apple.CoreSimulator.SimRuntime.iOS-26-5": [
    {"udid": "PAD", "name": "iPhone by name only", "isAvailable": true, "deviceTypeIdentifier": "com.apple.CoreSimulator.SimDeviceType.iPad-Air"},
    {"udid": "GONE", "name": "Unavailable", "isAvailable": false, "deviceTypeIdentifier": "com.apple.CoreSimulator.SimDeviceType.iPhone-17"},
    {"udid": "NEW", "name": "Anything", "isAvailable": true, "deviceTypeIdentifier": "com.apple.CoreSimulator.SimDeviceType.iPhone-17-Pro"}],
  "com.apple.CoreSimulator.SimRuntime.watchOS-99-0": [
    {"udid": "WATCH", "name": "Watch", "isAvailable": true, "deviceTypeIdentifier": "com.apple.CoreSimulator.SimDeviceType.Apple-Watch"}]
}}
JSON
echo '{"devices": {}}' > "$ROOT/empty.json"

pass() { echo "ok $1"; }
fail() {
  echo "FAIL $1${2:+: $2}"
  failures=$((failures + 1))
}

# run [NAME=VALUE ...] -- <command of ios.sh ...>
run() {
  local vars=()
  while [ "$1" != -- ]; do
    vars+=("$1")
    shift
  done
  shift
  : > "$ROOT/log"
  : > "$ROOT/outputs"
  : > "$ROOT/summary"
  rm -rf "${ROOT:?}/out" "${ROOT:?}/home"
  mkdir -p "$ROOT/home"
  RC=0
  env -i PATH="$ROOT/bin:$PATH" HOME="$ROOT/home" LOG="$ROOT/log" LIST="$ROOT/list.json" NX_IOS_APP="$ROOT/App.app" \
    NX_IOS_WAIT=0 NX_IOS_REPORT_WAIT=0 GITHUB_OUTPUT="$ROOT/outputs" GITHUB_STEP_SUMMARY="$ROOT/summary" \
    "${vars[@]}" bash "$ROOT/repo/scripts/ios.sh" "$@" > "$ROOT/text" 2>&1 || RC=$?
}

has() { grep -qF -- "$2" "$ROOT/$1"; }

for brand in nx sto STO; do
  run BRAND="$brand" -- plan
  [ "$RC" = 0 ] && has outputs "brand=$(echo "$brand" | tr '[:upper:]' '[:lower:]')" && has summary "Máy Mac có thể phải chờ lâu" &&
    pass "plan takes the brand $brand" || fail "plan takes the brand $brand" "$(cat "$ROOT/text")"
done

run BRAND= -- plan
[ "$RC" = 0 ] && has outputs "brand=sto" && pass "plan without a brand takes sto" || fail "plan without a brand takes sto" "$(cat "$ROOT/text")"

# shellcheck disable=SC2016  # the last one must reach the script as written
for brand in unknown '../sto' 'sto;true' '$(true)'; do
  run BRAND="$brand" -- plan
  [ "$RC" != 0 ] && [ ! -s "$ROOT/outputs" ] && [ ! -s "$ROOT/summary" ] &&
    pass "plan refuses the brand $brand" || fail "plan refuses the brand $brand" "$(cat "$ROOT/text")"
done

sleep 600 &
alive=$!
true &
dead=$!
wait "$dead"

run PID="$alive" -- simulator "$ROOT/out"
[ "$RC" = 0 ] && pass "a running app passes" || fail "a running app passes" "$(cat "$ROOT/text")"
has log "simctl bootstatus NEW -b" && has log "simctl install NEW $ROOT/App.app" && has log "simctl launch NEW example.invalid.chat" &&
  pass "the available iPhone of the newest iOS is chosen" || fail "the available iPhone of the newest iOS is chosen" "$(cat "$ROOT/log")"
[ -s "$ROOT/out/first-screen-light.png" ] && [ -s "$ROOT/out/first-screen-dark.png" ] &&
  has log "simctl ui NEW appearance light" && has log "simctl ui NEW appearance dark" &&
  pass "a picture in light and in dark" || fail "a picture in light and in dark" "$(cat "$ROOT/log")"

run PID="$dead" -- simulator "$ROOT/out"
[ "$RC" != 0 ] && has text "is gone" && [ ! -e "$ROOT/out/first-screen-light.png" ] &&
  pass "a dead process fails" || fail "a dead process fails" "$(cat "$ROOT/text")"

run PID="$dead" CRASH=1 -- simulator "$ROOT/out"
[ "$RC" != 0 ] && has text "the end of the report" && [ -f "$ROOT/out/Chat-2026-01-01.ips" ] &&
  pass "a crash report is printed and kept" || fail "a crash report is printed and kept" "$(cat "$ROOT/text")"

run PID="$alive" CRASH=1 -- simulator "$ROOT/out"
[ "$RC" != 0 ] && has text "left a crash report" && has text "the end of the report" &&
  pass "a new crash report fails a running app" || fail "a new crash report fails a running app" "$(cat "$ROOT/text")"

run PID="$alive" LIST="$ROOT/empty.json" -- simulator "$ROOT/out"
[ "$RC" != 0 ] && has text "No available iPhone" && pass "no iPhone fails" || fail "no iPhone fails" "$(cat "$ROOT/text")"

[ "$failures" = 0 ] || { echo "$failures failed"; exit 1; }
echo "All passed"
