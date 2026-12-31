#!/usr/bin/env bash
# What the workflow ios.yml does, so that it can be run on any Mac and tested without one (scripts/ios.test.sh).
#
#   ios.sh plan              refuses an unknown brand (BRAND, default sto) before a Mac is asked for
#   ios.sh simulator <out>   starts the built app in an iPhone simulator and takes a picture of its first screen in
#                            light and in dark; fails when the app does not keep running
#
# simulator needs Xcode and the app built for iossimulator-arm64 (docs/deploy/ios.md). It signs in nowhere.
#
#   NX_IOS_APP          the .app folder (default: the one the build left in artifacts/)
#   NX_IOS_WAIT         seconds the app has to keep running (default 30)
#   NX_IOS_REPORT_WAIT  seconds to wait for the crash report of a process that is gone (default 20)
#
# Runs with the bash 3.2 of macOS.
set -euo pipefail

die() {
  echo "::error::$*" >&2
  exit 1
}

root="$(cd "$(dirname "$0")/.." && pwd)"

plan() {
  local brand
  brand="$(printf '%s' "${BRAND:-sto}" | tr '[:upper:]' '[:lower:]')"
  [[ "$brand" =~ ^[a-z0-9]+(-[a-z0-9]+)*$ ]] || die "Invalid brand '$brand'"
  [ "$brand" = nx ] || [ -f "$root/brands/$brand/brand.props" ] || die "Unknown brand '$brand' (no brands/$brand/brand.props)"

  echo "brand=$brand" >> "${GITHUB_OUTPUT:-/dev/stdout}"
  echo "Máy Mac có thể phải chờ lâu. Không workflow nào khác chờ bước này, bạn có thể đóng trang." \
    >> "${GITHUB_STEP_SUMMARY:-/dev/stdout}"
}

# The udid and name of an available iPhone of the newest iOS, from the list of simctl on standard input.
choose_phone() {
  python3 -I -c '
import json, re, sys

found = []
for runtime, devices in json.load(sys.stdin).get("devices", {}).items():
    version = re.search(r"SimRuntime\.iOS-([0-9-]+)$", runtime)
    if not version:
        continue
    for device in devices:
        kind = device.get("deviceTypeIdentifier", "")
        if device.get("isAvailable") and ".SimDeviceType.iPhone-" in kind:
            found.append((tuple(int(part) for part in version[1].split("-")), device["udid"], device["name"]))
if not found:
    sys.exit("No available iPhone simulator: add one in Xcode, Settings, Components")
newest = max(entry[0] for entry in found)
print(*next(entry[1:] for entry in found if entry[0] == newest), sep="\t")
'
}

# A value of the app's Info.plist, which the build writes in the binary form.
plist_value() {
  python3 -I -c '
import plistlib, sys

with open(sys.argv[1], "rb") as file:
    print(plistlib.load(file)[sys.argv[2]])
' "$1" "$2"
}

built_app() {
  local found
  found="$(find "$root/artifacts/bin/Nx.iOS" -maxdepth 2 -type d -name '*.app' -path '*iossimulator*' 2> /dev/null | head -n 1)"
  [ -n "$found" ] || die "No app built for the simulator under artifacts/bin/Nx.iOS (docs/deploy/ios.md)"
  echo "$found"
}

# The crash reports of this app that were written after the file $marker.
new_reports() {
  [ -d "$reports" ] || return 0
  find "$reports" -type f \( -name "$executable*.ips" -o -name "$executable*.crash" \) -newer "$marker"
}

fail_start() {
  local report
  report="$(new_reports | head -n 1)"
  if [ -z "$report" ] && ! kill -0 "$pid" 2> /dev/null; then
    # The system writes the report a moment after the process ends.
    local deadline=$((SECONDS + ${NX_IOS_REPORT_WAIT:-20}))
    while [ -z "$report" ] && [ "$SECONDS" -lt "$deadline" ]; do
      sleep 1
      report="$(new_reports | head -n 1)"
    done
  fi

  xcrun simctl io "$udid" screenshot "$out/failure.png" > /dev/null 2>&1 || true
  xcrun simctl spawn "$udid" log show --last 3m --style compact --predicate "process == \"$executable\"" \
    > "$out/device.log" 2> /dev/null || true
  echo "--- the last lines of the app in the device's log" >&2
  tail -n 60 "$out/device.log" >&2 || true
  if [ -n "$report" ]; then
    cp "$report" "$out/"
    echo "--- the end of the crash report $(basename "$report")" >&2
    tail -n 80 "$report" >&2
  else
    echo "No crash report was found in $reports" >&2
  fi

  die "$*"
}

# start <light|dark>: starts the app afresh, waits, checks that it still runs and takes the picture.
start() {
  local appearance="$1" launched
  xcrun simctl ui "$udid" appearance "$appearance"
  xcrun simctl terminate "$udid" "$bundle" > /dev/null 2>&1 || true
  touch "$marker"
  launched="$(xcrun simctl launch "$udid" "$bundle")" || die "The app could not be launched"
  pid="${launched##*: }"
  [[ "$pid" =~ ^[0-9]+$ ]] || die "simctl launch named no process: $launched"

  sleep "${NX_IOS_WAIT:-30}"
  # A simulator's app is a process of the Mac itself.
  kill -0 "$pid" 2> /dev/null || fail_start "The app ($appearance) is gone ${NX_IOS_WAIT:-30} seconds after its start"
  [ -z "$(new_reports)" ] || fail_start "The app ($appearance) left a crash report"

  xcrun simctl io "$udid" screenshot "$out/first-screen-$appearance.png"
  echo "ok the app runs ($appearance): $out/first-screen-$appearance.png"
}

simulator() {
  local app phone name
  mkdir -p "$1"
  out="$(cd "$1" && pwd)"
  app="${NX_IOS_APP:-}"
  [ -n "$app" ] || app="$(built_app)"
  [ -f "$app/Info.plist" ] || die "No app at $app"
  bundle="$(plist_value "$app/Info.plist" CFBundleIdentifier)"
  executable="$(plist_value "$app/Info.plist" CFBundleExecutable)"
  reports="$HOME/Library/Logs/DiagnosticReports"
  marker="$(mktemp)"
  trap 'rm -f "${marker:?}"' EXIT

  phone="$(xcrun simctl list --json | choose_phone)"
  udid="${phone%%$'\t'*}"
  name="${phone#*$'\t'}"
  echo "Simulator: $name ($udid), app $bundle"

  # Boots the device when it is off and returns when it is up.
  xcrun simctl bootstatus "$udid" -b
  xcrun simctl install "$udid" "$app"

  start light
  start dark
  xcrun simctl ui "$udid" appearance light
}

case "${1:-}" in
  plan) plan ;;
  simulator) simulator "${2:?usage: ios.sh simulator <out>}" ;;
  *) die "usage: ios.sh plan | simulator <out>" ;;
esac
