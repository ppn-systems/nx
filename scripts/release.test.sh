#!/usr/bin/env bash
# Tests scripts/release.sh with stand-ins for gh and curl: nothing real is called. Needs bash, jq and python3.
# shellcheck disable=SC2015  # "a && pass || fail" is meant: pass cannot fail
set -uo pipefail

SRC="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(mktemp -d)"
trap 'rm -rf "$ROOT"' EXIT
failures=0

mkdir -p "$ROOT/bin" "$ROOT/repo/scripts" "$ROOT/repo/brands/sto"
cp "$SRC/build-release-manifest.py" "$ROOT/repo/scripts/"
echo '{}' > "$ROOT/repo/brands/sto/brand.json"
echo '<BrandAssemblyName>STO</BrandAssemblyName>' > "$ROOT/repo/brands/sto/brand.props"

# The stand-in for gh: logs every call. The release of the tag under test is $STATE (missing, draft, published,
# prerelease, broken) and holds the files in $ASSETS.
cat > "$ROOT/bin/gh" <<'GH'
#!/usr/bin/env bash
echo "gh $*" >> "$LOG"
case "$1 $2" in
  "api repos/o/r/git/matching-refs/tags/v1.2.3")
    # A tag whose name only starts the same is listed too.
    echo refs/tags/v1.2.30
    if [ -n "$TAG_COMMIT" ]; then echo refs/tags/v1.2.3; fi
    ;;
  "api repos/o/r/commits/tags/v1.2.3")
    echo "$TAG_COMMIT"
    ;;
  "release view")
    if [ "$3" = channel-stable ]; then [ "$CHANNEL" = exists ]; exit; fi
    case "$STATE" in
      missing) echo "release not found" >&2; exit 1 ;;
      broken) echo "HTTP 502: Bad Gateway" >&2; exit 1 ;;
    esac
    draft=false pre=false
    [ "$STATE" = draft ] && draft=true
    [ "$STATE" = prerelease ] && pre=true
    ls -1 "$ASSETS" | jq -R . | jq -cs --argjson d "$draft" --argjson p "$pre" \
      '{isDraft: $d, isPrerelease: $p, assets: map({name: .})}'
    ;;
  "release download")
    cp "$ASSETS/$5" "$7/$5"
    ;;
  "release upload" | "release create")
    # What is uploaded is on the release for the next run; what goes to channel-stable is kept apart.
    into="$ASSETS"
    [ "$3" = channel-stable ] && into="$CHANNEL_FILES"
    for arg in "${@:4}"; do
      [ -f "$arg" ] && [ "${take:-}" != notes ] && [ "${arg##*/}" != notes.md ] && cp "$arg" "$into/"
      if [ "${arg##*/}" = SHA256SUMS.txt ]; then cp "$arg" "$UPLOADED_SUMS"; fi
      if [ "$arg" = --notes-file ]; then take=notes; elif [ "${take:-}" = notes ]; then cp "$arg" "$UPLOADED_NOTES"; take=; fi
    done
    ;;
esac
GH
cat > "$ROOT/bin/curl" <<'CURL'
#!/usr/bin/env bash
echo "curl ${*: -1}" >> "$LOG"
[ "$DOWNLOAD" = ok ]
CURL
chmod +x "$ROOT/bin/gh" "$ROOT/bin/curl"

pass() { echo "ok $1"; }
fail() {
  echo "FAIL $1${2:+: $2}"
  failures=$((failures + 1))
}

# run <command> [NAME=VALUE ...]: a fresh environment with the defaults of a run by hand of 1.2.3.
run() {
  local command="$1"
  shift
  : > "$ROOT/log"
  : > "$ROOT/outputs"
  : > "$ROOT/summary"
  rm -rf "$ROOT/sums" "$ROOT/notes" "$ROOT/channel"
  mkdir -p "$ROOT/channel"
  RC=0
  (cd "$ROOT/repo" && env -i PATH="$ROOT/bin:$PATH" HOME="$ROOT" RUNNER_TEMP="$ROOT" \
    LOG="$ROOT/log" ASSETS="$ROOT/assets" CHANNEL_FILES="$ROOT/channel" UPLOADED_SUMS="$ROOT/sums" UPLOADED_NOTES="$ROOT/notes" \
    GITHUB_OUTPUT="$ROOT/outputs" GITHUB_STEP_SUMMARY="$ROOT/summary" GITHUB_SHA=abc123 GH_REPO=o/r \
    STATE=missing CHANNEL=exists DOWNLOAD=ok TAG_COMMIT= \
    EVENT_NAME=workflow_dispatch INPUT_VERSION=1.2.3 INPUT_SERVER=true INPUT_ANDROID=true INPUT_WINDOWS=true \
    INPUT_IMAGE=none INPUT_PRERELEASE=false INPUT_BRAND= ALL_SERVICES='["host","fcm"]' \
    TAG=v1.2.3 VERSION=1.2.3 PRERELEASE=false ANDROID=true WINDOWS=true ANDROID_RESULT=success ANDROID_BUILT=true \
    WINDOWS_RESULT=success BRANDS_MATRIX='["nx","sto"]' NOTES="the notes" FILES_DIR="$ROOT/files" \
    "$@" bash "$SRC/release.sh" "$command") > "$ROOT/out" 2>&1 || RC=$?
}

# The files a build leaves behind.
built() {
  rm -rf "$ROOT/files" "$ROOT/assets"
  mkdir -p "$ROOT/files" "$ROOT/assets"
  local app
  for app in Nx STO; do
    echo "$app apk" > "$ROOT/files/$app-1.2.3-android.apk"
    echo "$app msi" > "$ROOT/files/$app-1.2.3-windows-x64.msi"
    echo "$app zip" > "$ROOT/files/$app-1.2.3-windows-x64.zip"
    echo "$app exe" > "$ROOT/files/$app-1.2.3-Install.exe"
  done
}

got() { grep -qxF -- "$1=$2" "$ROOT/outputs"; }
logged() { grep -q -- "$1" "$ROOT/log"; }
line_of() { grep -n -m1 -- "$1" "$ROOT/log" | cut -d: -f1; }
ok() { [ "$RC" = 0 ] || { fail "$1" "exit $RC: $(cat "$ROOT/out")"; return 1; }; }

# ---- plan

run plan INPUT_VERSION=v1.2.3
ok plan_by_hand && got version 1.2.3 && got tag v1.2.3 && got prerelease false && got matrix '["host","fcm"]' &&
  got android true && got windows true && got brands_matrix '["nx","sto"]' &&
  pass plan_by_hand || fail plan_by_hand "$(cat "$ROOT/outputs")"

run plan INPUT_VERSION=1.2.3-rc.1
ok plan_dash && got prerelease true && pass plan_dash_is_prerelease || fail plan_dash_is_prerelease

run plan INPUT_PRERELEASE=true
ok plan_box && got prerelease true && pass plan_prerelease_box || fail plan_prerelease_box

mkdir -p "$ROOT/assets"
run plan INPUT_PRERELEASE=true STATE=published
[ "$RC" != 0 ] && grep -q "already an official release" "$ROOT/out" && pass plan_test_over_official || fail plan_test_over_official

run plan INPUT_PRERELEASE=true STATE=broken
[ "$RC" != 0 ] && grep -q "Cannot read release" "$ROOT/out" && pass plan_unreadable_release || fail plan_unreadable_release

for state in draft prerelease; do
  run plan INPUT_PRERELEASE=true STATE="$state"
  ok "plan_test_over_$state" && got prerelease true && pass "plan_test_over_$state" || fail "plan_test_over_$state"
done

run plan STATE=published
ok plan_official_again && got prerelease false && pass plan_official_again || fail plan_official_again

run plan INPUT_IMAGE=fcm INPUT_BRAND=STO
ok plan_image && got matrix '["fcm"]' && got android false && got windows false && got brands_matrix '["sto"]' &&
  pass plan_single_image || fail plan_single_image "$(cat "$ROOT/outputs")"

run plan INPUT_SERVER=false INPUT_ANDROID=false
ok plan_windows && got matrix '[]' && got windows true && pass plan_one_app || fail plan_one_app

run plan INPUT_SERVER=false INPUT_ANDROID=false INPUT_WINDOWS=false
[ "$RC" != 0 ] && grep -q "Nothing is selected" "$ROOT/out" && pass plan_nothing || fail plan_nothing

run plan INPUT_IMAGE=nope
[ "$RC" != 0 ] && pass plan_unknown_image || fail plan_unknown_image

run plan INPUT_VERSION=latest
[ "$RC" != 0 ] && pass plan_windows_version || fail plan_windows_version

run plan EVENT_NAME=release RELEASE_TAG=v2.0.0 RELEASE_PRERELEASE=true
ok plan_release && got version 2.0.0 && got tag v2.0.0 && got prerelease true && got matrix '["host","fcm"]' &&
  pass plan_published_release || fail plan_published_release "$(cat "$ROOT/outputs")"

# ---- publish

built
run publish
ok new_release && logged "gh release create v1.2.3 " && logged "--latest$" && ! logged "--prerelease " &&
  grep -q "the notes" "$ROOT/notes" && [ "$(wc -l < "$ROOT/sums")" = 8 ] &&
  [ "$(line_of 'gh release create v1.2.3')" -lt "$(line_of '^curl ')" ] &&
  [ "$(line_of '^curl ')" -lt "$(line_of 'gh release upload channel-stable')" ] &&
  logged "gh release upload channel-stable .*sto-latest.json" &&
  grep -q '^files<<' "$ROOT/outputs" &&
  pass new_release || fail new_release "$(cat "$ROOT/log" "$ROOT/out")"
(cd "$ROOT/files" && sha256sum -c --quiet "$ROOT/sums") && pass sums_match_the_files || fail sums_match_the_files

run publish CHANNEL=missing
ok new_channel && logged "gh release create channel-stable .*--latest=false" &&
  pass channel_is_never_newest || fail channel_is_never_newest "$(cat "$ROOT/log")"

# An existing release holds a file with a line, a file without one, a file this run replaces and a line of a file
# that is gone.
built
echo kept > "$ROOT/assets/kept.zip"
echo unlisted > "$ROOT/assets/unlisted.zip"
echo old > "$ROOT/assets/Nx-1.2.3-android.apk"
printf '%s\n' "1111  kept.zip" "2222  Nx-1.2.3-android.apk" "3333  gone.zip" > "$ROOT/assets/SHA256SUMS.txt"
run publish STATE=published
ok existing && logged "gh release upload v1.2.3 " && ! logged "gh release create v1.2.3" && ! logged "gh release edit" &&
  grep -qx "1111  kept.zip" "$ROOT/sums" &&
  grep -qx "$(sha256sum "$ROOT/assets/unlisted.zip" | cut -d' ' -f1)  unlisted.zip" "$ROOT/sums" &&
  grep -qx "$(sha256sum "$ROOT/files/Nx-1.2.3-android.apk" | cut -d' ' -f1)  Nx-1.2.3-android.apk" "$ROOT/sums" &&
  ! grep -q gone.zip "$ROOT/sums" && [ "$(wc -l < "$ROOT/sums")" = 10 ] &&
  pass existing_release || fail existing_release "$(cat "$ROOT/log" "$ROOT/out")"

built
run publish STATE=prerelease
ok promoted && logged "gh release edit v1.2.3 --prerelease=false --latest$" &&
  pass existing_release_follows_the_plan || fail existing_release_follows_the_plan "$(cat "$ROOT/log" "$ROOT/out")"

run publish STATE=draft
ok draft && logged "gh release edit v1.2.3 --draft=false --target abc123 --prerelease=false --latest$" &&
  [ ! -e "$ROOT/notes" ] &&
  [ "$(line_of 'gh release upload v1.2.3')" -lt "$(line_of 'gh release edit')" ] &&
  [ "$(line_of 'gh release edit')" -lt "$(line_of 'gh release upload channel-stable')" ] &&
  pass existing_draft || fail existing_draft "$(cat "$ROOT/log" "$ROOT/out")"

run publish STATE=draft TAG_COMMIT=def456
ok draft_tag_elsewhere && grep -q "::warning::.*v1.2.3.*def456.*abc123" "$ROOT/out" &&
  logged "gh release edit v1.2.3 --draft=false" &&
  pass draft_with_a_tag_elsewhere || fail draft_with_a_tag_elsewhere "$(cat "$ROOT/log" "$ROOT/out")"

run publish STATE=draft TAG_COMMIT=abc123
ok draft_tag_here && ! grep -q "::warning::" "$ROOT/out" &&
  pass draft_with_a_tag_on_the_built_commit || fail draft_with_a_tag_on_the_built_commit "$(cat "$ROOT/out")"

run publish PRERELEASE=true
ok pre && logged "gh release create v1.2.3 .*--prerelease --latest=false" && ! logged channel-stable && ! logged "^curl" &&
  pass prerelease || fail prerelease "$(cat "$ROOT/log" "$ROOT/out")"

run publish ANDROID_RESULT=failure ANDROID_BUILT=
[ "$RC" != 0 ] && [ ! -s "$ROOT/log" ] && pass one_app_failed || fail one_app_failed "$(cat "$ROOT/log" "$ROOT/out")"

rm "$ROOT"/files/*.msi "$ROOT"/files/*.zip "$ROOT"/files/*.exe
run publish WINDOWS_RESULT=failure
[ "$RC" != 0 ] && [ ! -s "$ROOT/log" ] && pass windows_failed || fail windows_failed "$(cat "$ROOT/log" "$ROOT/out")"
built

# The Android job is skipped when the check before it failed.
run publish ANDROID_RESULT=skipped ANDROID_BUILT=
[ "$RC" != 0 ] && [ ! -s "$ROOT/log" ] && pass android_check_failed || fail android_check_failed

rm "$ROOT"/files/*.apk
run publish ANDROID_BUILT=false
ok no_key && grep -q "::warning::.*no APK" "$ROOT/out" && logged "gh release create v1.2.3" &&
  pass no_signing_key || fail no_signing_key "$(cat "$ROOT/log" "$ROOT/out")"

rm "$ROOT"/files/*
run publish ANDROID_BUILT=false WINDOWS=false WINDOWS_RESULT=skipped
ok only_apk_no_key && [ ! -s "$ROOT/log" ] && pass only_android_without_key || fail only_android_without_key

built
run publish DOWNLOAD=no
[ "$RC" != 0 ] && ! logged channel-stable && pass files_not_downloadable || fail files_not_downloadable "$(cat "$ROOT/log")"

run publish STATE=broken
[ "$RC" != 0 ] && ! logged "gh release create" && ! logged "gh release upload" &&
  pass release_unreadable || fail release_unreadable "$(cat "$ROOT/log" "$ROOT/out")"

run publish NOTES=
[ "$RC" != 0 ] && ! logged "gh release create" && pass new_release_without_notes || fail new_release_without_notes

# ---- one version built in two runs

manifest() { jq -r '.artifacts | keys | join(" ")' "$ROOT/channel/$1-latest.json"; }

built
rm "$ROOT"/files/*.msi "$ROOT"/files/*.zip "$ROOT"/files/*.exe
run publish WINDOWS=false WINDOWS_RESULT=skipped
ok first_run && [ "$(manifest nx)" = "android-apk" ] || fail android_first "$(cat "$ROOT/log" "$ROOT/out")"
rm "$ROOT"/files/*.apk
for app in Nx STO; do
  echo "$app msi" > "$ROOT/files/$app-1.2.3-windows-x64.msi"
  echo "$app zip" > "$ROOT/files/$app-1.2.3-windows-x64.zip"
  echo "$app exe" > "$ROOT/files/$app-1.2.3-Install.exe"
done
run publish STATE=published ANDROID=false ANDROID_RESULT=skipped ANDROID_BUILT=
ok second_run && [ "$(manifest nx)" = "android-apk win-x64 win-x64-install win-x64-msi" ] &&
  [ "$(manifest sto)" = "android-apk win-x64 win-x64-install win-x64-msi" ] &&
  logged "^curl .*/Nx-1.2.3-android.apk" &&
  pass windows_in_a_second_run || fail windows_in_a_second_run "$(cat "$ROOT/log" "$ROOT/out")"

built
rm "$ROOT"/files/*.msi "$ROOT"/files/*.zip "$ROOT"/files/*.exe
echo old > "$ROOT/assets/Nx-1.2.2-windows-x64.msi"
run publish STATE=published WINDOWS=false WINDOWS_RESULT=skipped
ok other_version && [ "$(manifest nx)" = "android-apk" ] && ! logged "download v1.2.3 --pattern Nx-1.2.3" &&
  pass other_version_is_not_taken || fail other_version_is_not_taken "$(cat "$ROOT/log" "$ROOT/out")"

built
rm "$ROOT"/files/*.apk
echo changed > "$ROOT/assets/Nx-1.2.3-android.apk"
echo "1111  Nx-1.2.3-android.apk" > "$ROOT/assets/SHA256SUMS.txt"
run publish STATE=published ANDROID=false ANDROID_RESULT=skipped
[ "$RC" != 0 ] && grep -q "does not match SHA256SUMS" "$ROOT/out" && ! logged "upload channel-stable" &&
  pass held_file_must_match || fail held_file_must_match "$(cat "$ROOT/log" "$ROOT/out")"

# ---- summary

run summary OWNER=Acme MATRIX='["host"]' IMAGES_RESULT=success FILES='| a.zip | 1 | `sha256:00` |'
ok summary && grep -q "abc123" "$ROOT/summary" && grep -q "a.zip" "$ROOT/summary" &&
  grep -q "ghcr.io/acme/nx-host:1.2.3" "$ROOT/summary" && pass summary || fail summary "$(cat "$ROOT/summary" "$ROOT/out")"

if [ "$failures" -ne 0 ]; then
  echo "$failures test(s) failed"
  exit 1
fi
echo "All release tests passed"
