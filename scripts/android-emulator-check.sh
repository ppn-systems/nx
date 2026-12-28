#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
#
# Starts a published x86_64 APK in an Android emulator and fails unless it works as far as it can without a server:
# the first screen is drawn, both languages are there, the server-address field opens the keyboard, a connect attempt
# ends in the network error, the app survives the background, and nothing crashed.
#
#   android-emulator-check.sh <apk>                  check the APK
#   android-emulator-check.sh google-services <file> write a stand-in google-services.json, so Firebase starts
#
# Uses the device adb already sees; without one it creates and boots an emulator with the SDK in ANDROID_HOME.
#
#   NX_CHECK_PACKAGE          the application id of the APK (default com.ppnsys.nx; another one for a brand build)
#   NX_CHECK_OUT              where screenshots and logs go (default: a new temporary directory)
#   NX_CHECK_TIMEOUT          seconds to wait for each screen (default 120; software emulation needs far more)
#   NX_CHECK_COLD_STARTS      cold starts to time (default 3)
#   NX_CHECK_EXPECT_FIREBASE  1: the APK was built with a google-services.json, so Firebase must have started
set -euo pipefail

package="${NX_CHECK_PACKAGE:-com.ppnsys.nx}"
image="system-images;android-34;default;x86_64"

# The stand-in names no real project; it only has the shape Firebase asks of an app before it starts.
if [ "${1:-}" = google-services ]; then
  key="A$(printf '0%.0s' {1..38})"
  cat > "${2:?where to write it}" <<EOF
{
  "project_info": { "project_number": "100000000000", "project_id": "nx-check", "storage_bucket": "nx-check.invalid" },
  "client": [
    {
      "client_info": {
        "mobilesdk_app_id": "1:100000000000:android:0000000000000000",
        "android_client_info": { "package_name": "$package" }
      },
      "api_key": [ { "current_key": "$key" } ]
    }
  ],
  "configuration_version": "1"
}
EOF
  exit 0
fi

apk="${1:?usage: android-emulator-check.sh <apk>}"
[ -f "$apk" ] || { echo "No APK at $apk" >&2; exit 1; }
out="${NX_CHECK_OUT:-$(mktemp -d)}"
mkdir -p "$out"
timeout_s="${NX_CHECK_TIMEOUT:-120}"
cold_starts="${NX_CHECK_COLD_STARTS:-3}"

# The first screen, and the same words in English (ui/Nx.UI.Core/Resources/Strings*.resx).
vi_label="Tên máy chủ" vi_button="Tiếp tục" vi_language="Tiếng Việt" vi_error="Không thể kết nối máy chủ"
en_label="Server" en_button="Continue" en_language="English"
placeholder="chat.congty.vn"

sdk="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}"
adb="$(command -v adb || true)"
[ -n "$adb" ] || adb="$sdk/platform-tools/adb"

a() { "$adb" "$@"; }
sh_() { "$adb" shell "$@" | tr -d '\r'; }

fail() {
  echo "::error::Android emulator check: $*" >&2
  a exec-out screencap -p > "$out/failure.png" 2> /dev/null || true
  a logcat -d > "$out/logcat.txt" 2> /dev/null || true
  # Without what uiautomator itself writes on every dump, which would be all that is left.
  local marked
  marked="$(grep -E "FATAL|AndroidRuntime|monodroid|Exception|$package" "$out/logcat.txt" 2> /dev/null \
    | grep -vE "AccessibilityNodeInfoDumper|uiautomator|Using default boot image|Leaving lock profiling|VM exiting|Shutting down VM|RuntimeInit" || true)"
  tail -n 40 <<< "$marked" >&2
  [ ! -f "$out/ui.xml" ] || { echo "On the screen:" >&2; screen_texts >&2 || true; }
  echo "Screenshot and full log: $out" >&2
  exit 1
}

ok() { echo "ok $*"; }

boot_emulator() {
  [ -n "$sdk" ] || { echo "ANDROID_HOME is not set and adb sees no device" >&2; exit 1; }
  # GitHub's Linux runners have KVM, but not for the runner's user.
  if [ -e /dev/kvm ] && [ ! -w /dev/kvm ] && sudo -n true 2> /dev/null; then
    sudo chmod 666 /dev/kvm
  fi
  local tools="$sdk/cmdline-tools/latest/bin"
  yes 2> /dev/null | "$tools/sdkmanager" --licenses > /dev/null || true
  "$tools/sdkmanager" "platform-tools" "emulator" "$image" > "$out/sdkmanager.log" 2>&1 \
    || { tail -n 30 "$out/sdkmanager.log" >&2; echo "sdkmanager failed" >&2; exit 1; }
  adb="$sdk/platform-tools/adb"
  # Said to both tools: avdmanager and the emulator do not agree on where a virtual device lives on every machine.
  # Not in $out: the device's disks are gigabytes, and $out is kept.
  ANDROID_AVD_HOME="$(mktemp -d)"
  export ANDROID_AVD_HOME
  echo no | "$tools/avdmanager" create avd -n nx-check -k "$image" -d pixel_5 --force > /dev/null
  nohup "$sdk/emulator/emulator" -avd nx-check -no-window -no-audio -no-boot-anim -no-snapshot \
    -gpu swiftshader_indirect > "$out/emulator.log" 2>&1 &
  local emulator_pid=$!
  local deadline=$((SECONDS + 600))
  until [ "$(sh_ getprop sys.boot_completed 2> /dev/null || true)" = 1 ]; do
    { [ "$SECONDS" -lt "$deadline" ] && kill -0 "$emulator_pid" 2> /dev/null; } || { tail -n 30 "$out/emulator.log" >&2; echo "The emulator did not boot" >&2; exit 1; }
    sleep 5
  done
}

# Reads the screen into $out/ui.xml. A dump fails while the screen still moves, so the caller asks again.
dump() {
  rm -f "$out/ui.xml"
  sh_ rm -f /sdcard/nx-ui.xml > /dev/null 2>&1 || true
  sh_ uiautomator dump /sdcard/nx-ui.xml > /dev/null 2>&1 || true
  a exec-out cat /sdcard/nx-ui.xml > "$out/ui.xml" 2> /dev/null || true
  grep -q "<hierarchy" "$out/ui.xml"
}

screen_texts() { grep -o 'text="[^"]\+"' "$out/ui.xml" | sed 's/^text=//'; }

# "left top right bottom" in the node's line of the dump.
node_bounds() {
  sed -n 's/.* bounds="\[\([0-9]*\),\([0-9]*\)\]\[\([0-9]*\),\([0-9]*\)\]".*/\1 \2 \3 \4/p'
}

# The first node of the dump that has this text in its tag. Read from a variable: a grep that leaves early in a pipe
# cuts the one before it off, which is noise at best and under pipefail a failure.
node_with() {
  local nodes
  nodes="$(grep -o '<node [^>]*>' "$out/ui.xml" || true)"
  grep -F -m1 "$1" <<< "$nodes" || true
}

# "left top right bottom" on the screen of the first node with exactly this text. Avalonia gives the places of its own
# nodes as seen from its view, which starts below the status bar, so the corner of the activity's content is added.
bounds_of() {
  local node left top right bottom x=0 y=0 unused
  node="$(node_with " text=\"$1\"")"
  # A field keeps its placeholder as its description once it holds text, which a brand build fills in for itself.
  [ -n "$node" ] || node="$(node_with " content-desc=\"$1\"")"
  [ -n "$node" ] || return 0
  read -r left top right bottom <<< "$(node_bounds <<< "$node")"
  if grep -qF " package=\"$package\"" <<< "$node"; then
    read -r x y unused <<< "$(node_bounds <<< "$(node_with ' resource-id="android:id/content"')")"
  fi
  echo "$((left + x)) $((top + y)) $((right + x)) $((bottom + y))"
}

tap_bounds() {
  local left top right bottom
  read -r left top right bottom <<< "$1"
  sh_ input tap $(((left + right) / 2)) $(((top + bottom) / 2))
}

wait_for() {
  local text="$1" deadline=$((SECONDS + timeout_s))
  while true; do
    if dump; then
      if grep -q "isn't responding" "$out/ui.xml"; then
        # A slow emulator, not a crash: wait it out. Said aloud, because on a phone it would matter.
        ! grep -q "Nx isn't responding" "$out/ui.xml" || echo "::warning::the app did not respond for a while"
        local wait_button
        wait_button="$(bounds_of Wait)" && [ -n "$wait_button" ] && tap_bounds "$wait_button"
      elif [ -n "$(bounds_of "$text")" ]; then
        return 0
      fi
    fi
    [ "$SECONDS" -lt "$deadline" ] || fail "'$text' did not appear within ${timeout_s}s"
    sleep 2
  done
}

tap() {
  wait_for "$1"
  tap_bounds "$(bounds_of "$1")"
}

# The accessibility tree can be there while nothing is painted: the pixels of the button must not be one flat colour.
drawn() {
  local left top right bottom
  read -r left top right bottom <<< "$(bounds_of "$1")"
  a exec-out screencap > "$out/screen.raw"
  python3 -I - "$out/screen.raw" "$left" "$top" "$right" "$bottom" <<'EOF'
import struct, sys
path, left, top, right, bottom = sys.argv[1], *map(int, sys.argv[2:])
data = open(path, "rb").read()
width, height = struct.unpack_from("<II", data)
header = len(data) - width * height * 4
colours = {data[header + (y * width + x) * 4:header + (y * width + x) * 4 + 3]
           for y in range(top, min(bottom, height)) for x in range(left, min(right, width))}
print(f"{len(colours)} colours in the button")
sys.exit(0 if len(colours) >= 8 else 1)
EOF
}

pid() { sh_ pidof "$package" || true; }

# The activity must be in front, with the same process as before.
still_running() {
  [ "$(pid)" = "$1" ] || fail "the app's process ended ($2)"
}

[ "$(a get-state 2> /dev/null || true)" = device ] || boot_emulator

# What a phone needs besides the .NET code: the SQLite library of the local store, for every ABI in the file.
# Searched from a variable, never through a pipe into `grep -q`: grep leaves at the first match, the writer is cut off,
# and pipefail calls that "not found".
entries="$(unzip -Z1 "$apk")"
abis="$(sed -n 's#^lib/\([^/]*\)/.*#\1#p' <<< "$entries" | sort -u)"
for abi in $abis; do
  grep -qx "lib/$abi/libsqlite3mc.so" <<< "$entries" || fail "the APK has no SQLite library for $abi"
done
ok "the APK holds the SQLite library ($(echo $abis))"

# Shown, not hidden: a hidden "not responding" kills the app without a word.
sh_ settings put global hide_error_dialogs 0
for scale in window_animation_scale transition_animation_scale animator_duration_scale; do
  sh_ settings put global "$scale" 0
done

a uninstall "$package" > /dev/null 2>&1 || true
# -g grants the notification permission, whose dialog would otherwise cover the first screen.
a install -g "$apk" > /dev/null || fail "the APK does not install"
activity="$(sh_ cmd package resolve-activity --brief "$package" | tail -n 1)"
a logcat -G 16M > /dev/null 2>&1 || true
a logcat -c

# Start, and the first screen.
sh_ am start -W -n "$activity" > "$out/am-start.txt" || fail "the app does not start"
wait_for "$vi_label"
wait_for "$vi_button"
drawn "$vi_button" || fail "the first screen is not painted"
a exec-out screencap -p > "$out/first-screen.png"
first_pid="$(pid)"
[ -n "$first_pid" ] || fail "no process"
ok "the first screen is drawn"

# Cold starts, timed to the first drawn frame of the activity's window.
times=()
for _ in $(seq 1 "$cold_starts"); do
  sh_ am force-stop "$package"
  sleep 2
  total="$(sh_ am start -W -n "$activity" | sed -n 's/^TotalTime: //p')"
  times+=("${total:-timeout}")
  wait_for "$vi_button"
done
median="$(printf '%s\n' "${times[@]}" | sort -n | sed -n "$(((${#times[@]} + 1) / 2))p")"
echo "cold start, ms to first frame: ${times[*]} (median $median)"
first_pid="$(pid)"

# The other language: the resources of both are in the file.
tap "$vi_language"
wait_for "$en_label"
wait_for "$en_button"
tap "$en_language"
wait_for "$vi_label"
still_running "$first_pid" "changing the language"
ok "Vietnamese and English"

# The server-address field, the keyboard, and a connect attempt to a name that never resolves.
tap "$placeholder"
deadline=$((SECONDS + timeout_s))
until grep -q "mInputShown=true" <<< "$(sh_ dumpsys input_method)"; do
  [ "$SECONDS" -lt "$deadline" ] || fail "the keyboard did not open for the server-address field"
  sleep 2
done
# Whatever a brand filled in goes first.
sh_ input keyevent KEYCODE_MOVE_END
sh_ input keyevent $(printf 'KEYCODE_DEL %.0s' {1..64})
sh_ input text "chat.invalid"
sleep 2
a exec-out screencap -p > "$out/keyboard.png"
still_running "$first_pid" "typing the server address"
ok "the server-address field takes text with the keyboard"
sh_ input keyevent KEYCODE_BACK
sleep 3
tap "$vi_button"
wait_for "$vi_error"
a exec-out screencap -p > "$out/connect-error.png"
still_running "$first_pid" "connecting"
ok "a connect attempt ends in the network error"

# To the background and back.
sh_ input keyevent KEYCODE_HOME
sleep 5
sh_ am start -W -n "$activity" > /dev/null
wait_for "$vi_error"
drawn "$vi_button" || fail "nothing is painted after coming back from the background"
still_running "$first_pid" "background and back"
ok "back from the background"

# The log, and the fault file of the app: its exception boundary keeps a fault from ending the process.
a logcat -d > "$out/logcat.txt"
crash_marks="FATAL EXCEPTION|FATAL UNHANDLED|Unhandled Exception|Fatal signal|MissingMethodException|MissingMemberException"
crash_marks="$crash_marks|TypeLoadException|TypeInitializationException|MissingManifestResourceException"
crash_marks="$crash_marks|DllNotFoundException|EntryPointNotFoundException|ClassNotFoundException: crc64|NoSuchMethodError"
if grep -E "$crash_marks" "$out/logcat.txt" | grep -E "$package|monodroid|mono-rt| $first_pid " > "$out/crashes.txt"; then
  cat "$out/crashes.txt" >&2
  fail "the log shows a crash"
fi
a root > /dev/null 2>&1 || true
a wait-for-device
[ "$(sh_ id -u)" = 0 ] || fail "adb has no root here, so the app's fault file cannot be read (use a default system image)"
faults="$(sh_ find "/data/data/$package" -name faults.log)"
if [ -n "$faults" ]; then
  sh_ cat "$faults" >&2
  fail "the app recorded a fault"
fi
ok "no crash in the log and no recorded fault"

if [ "${NX_CHECK_EXPECT_FIREBASE:-0}" = 1 ]; then
  grep -q "FirebaseApp initialization successful" "$out/logcat.txt" || fail "Firebase did not start"
  ok "Firebase started"
fi
echo "Android emulator check passed"
