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
    case "$STATE" in
      missing) echo "release not found" >&2; exit 1 ;;
      broken) echo "HTTP 502: Bad Gateway" >&2; exit 1 ;;
    esac
    draft=false pre=false
    [ "$STATE" = draft ] && draft=true
    [ "$STATE" = prerelease ] && pre=true
    ls -1 "$ASSETS" | jq -R . | jq -cs --argjson d "$draft" --argjson p "$pre" \
      '{isDraft: $d, isPrerelease: $p, assets: map({name: .}), body: $ENV.BODY}'
    ;;
  "release delete-asset")
    rm "$ASSETS/$4"
    ;;
  "release download")
    cp "$ASSETS/$5" "$7/$5"
    ;;
  "release upload" | "release create")
    # What is uploaded is on the release for the next run.
    for arg in "${@:4}"; do
      [ -f "$arg" ] && [ "${take:-}" != notes ] && [ "${arg##*/}" != notes.md ] && cp "$arg" "$ASSETS/"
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
  rm -rf "$ROOT/sums" "$ROOT/notes"
  RC=0
  (cd "$ROOT/repo" && env -i PATH="$ROOT/bin:$PATH" HOME="$ROOT" RUNNER_TEMP="$ROOT" \
    LOG="$ROOT/log" ASSETS="$ROOT/assets" UPLOADED_SUMS="$ROOT/sums" UPLOADED_NOTES="$ROOT/notes" \
    GITHUB_OUTPUT="$ROOT/outputs" GITHUB_STEP_SUMMARY="$ROOT/summary" GITHUB_SHA=abc123 GH_REPO=o/r \
    STATE=missing DOWNLOAD=ok TAG_COMMIT= BODY= \
    EVENT_NAME=workflow_dispatch INPUT_VERSION=1.2.3 INPUT_ANDROID=true INPUT_WINDOWS=true \
    INPUT_IMAGE=all INPUT_BRAND= ALL_SERVICES='["host","fcm"]' \
    TAG=v1.2.3 VERSION=1.2.3 ANDROID=true WINDOWS=true ANDROID_CHECK_RESULT=success ANDROID_RESULT=success ANDROID_BUILT=true \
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
    echo "$app msi" > "$ROOT/files/$app-1.2.3-windows.msi"
    echo "$app zip" > "$ROOT/files/$app-1.2.3-windows-x64.zip"
    echo "$app zip x86" > "$ROOT/files/$app-1.2.3-windows-x86.zip"
  done
}

got() { grep -qxF -- "$1=$2" "$ROOT/outputs"; }
logged() { grep -q -- "$1" "$ROOT/log"; }
line_of() { grep -n -m1 -- "$1" "$ROOT/log" | cut -d: -f1; }
ok() { [ "$RC" = 0 ] || { fail "$1" "exit $RC: $(cat "$ROOT/out")"; return 1; }; }

# ---- plan

run plan-apps INPUT_VERSION=v1.2.3
ok plan_by_hand && got version 1.2.3 && got tag v1.2.3 && ! grep -q '^prerelease=' "$ROOT/outputs" &&
  got android true && got windows true && got brands_matrix '["nx","sto"]' && [ ! -s "$ROOT/log" ] &&
  pass plan_by_hand || fail plan_by_hand "$(cat "$ROOT/outputs" "$ROOT/log")"

run plan-apps INPUT_VERSION=1.2.3-rc.1
ok plan_dash && got version 1.2.3-rc.1 && got tag v1.2.3-rc.1 && pass plan_dash_version || fail plan_dash_version

run plan-apps INPUT_BRAND=STO
ok plan_brand && got brand sto && got brands_matrix '["sto"]' && pass plan_one_brand || fail plan_one_brand "$(cat "$ROOT/outputs")"

run plan-apps INPUT_BRAND="STO, nx, sto"
ok plan_multi_brand && got brand sto,nx && got brands_matrix '["sto","nx"]' && pass plan_multi_brand || fail plan_multi_brand "$(cat "$ROOT/outputs" "$ROOT/out")"

run plan-apps INPUT_BRAND="sto,production"
[ "$RC" != 0 ] && grep -q "Unknown brand 'production'" "$ROOT/out" && pass plan_unknown_brand || fail plan_unknown_brand "$(cat "$ROOT/out")"

for bad in ",sto" "sto," "sto,,nx" "bad brand"; do
  run plan-apps INPUT_BRAND="$bad"
  [ "$RC" != 0 ] && pass "plan_invalid_brand ($bad)" || fail "plan_invalid_brand ($bad)" "$(cat "$ROOT/outputs" "$ROOT/out")"
done

run plan-apps INPUT_ANDROID=false
ok plan_windows && got android false && got windows true && pass plan_one_app || fail plan_one_app

run plan-apps INPUT_ANDROID=false INPUT_WINDOWS=false
[ "$RC" != 0 ] && grep -q "Nothing is selected" "$ROOT/out" && pass plan_nothing || fail plan_nothing

run plan-apps INPUT_VERSION=latest
[ "$RC" != 0 ] && pass plan_windows_version || fail plan_windows_version

# ---- plan of the images

run plan-images INPUT_VERSION=v1.2.3
ok images_all && got version 1.2.3 && got matrix '["host","fcm"]' && [ ! -s "$ROOT/log" ] && pass images_all || fail images_all

run plan-images INPUT_IMAGE=fcm
ok images_one && got matrix '["fcm"]' && pass images_one || fail images_one "$(cat "$ROOT/outputs")"

run plan-images INPUT_IMAGE=nope
[ "$RC" != 0 ] && grep -q "No image is called" "$ROOT/out" && pass images_unknown || fail images_unknown

run plan-images INPUT_VERSION="1.2.3 x"
[ "$RC" != 0 ] && grep -q "Invalid version" "$ROOT/out" && pass images_version || fail images_version

run plan-images EVENT_NAME=release RELEASE_TAG=v2.0.0 INPUT_VERSION= INPUT_IMAGE=
ok images_release && got version 2.0.0 && got matrix '["host","fcm"]' && pass images_release || fail images_release

# ---- publish

built
run publish
ok new_draft && logged "gh release create v1.2.3 .*--draft$" && ! logged "--prerelease" && ! logged "--latest" &&
  grep -q "the notes" "$ROOT/notes" && [ "$(wc -l < "$ROOT/sums")" = 8 ] &&
  ! logged "^curl " &&
  [ "$(line_of 'gh release create v1.2.3')" -lt "$(line_of 'gh release upload v1.2.3 .*-latest.json')" ] &&
  logged "gh release upload v1.2.3 .*nx-latest.json .*sto-latest.json" && ! logged "gh release .* channel" &&
  grep -q '^files<<' "$ROOT/outputs" &&
  pass new_draft || fail new_draft "$(cat "$ROOT/log" "$ROOT/out")"
(cd "$ROOT/files" && sha256sum -c --quiet "$ROOT/sums") && pass sums_match_the_files || fail sums_match_the_files

# An existing release holds a file with a line, a file without one, a file this run replaces and a line of a file
# that is gone.
built
echo kept > "$ROOT/assets/kept.zip"
echo unlisted > "$ROOT/assets/unlisted.zip"
echo old > "$ROOT/assets/Nx-1.2.3-android.apk"
echo '{}' > "$ROOT/assets/nx-latest.json"
printf '%s\n' "1111  kept.zip" "2222  Nx-1.2.3-android.apk" "3333  gone.zip" > "$ROOT/assets/SHA256SUMS.txt"
run publish STATE=published
ok existing && logged "gh release upload v1.2.3 " && ! logged "gh release create v1.2.3" && ! logged "gh release edit" &&
  [ "$(line_of '^curl ')" -lt "$(line_of 'gh release upload v1.2.3 .*-latest.json')" ] &&
  logged "gh release upload v1.2.3 .*nx-latest.json .*sto-latest.json" &&
  grep -qx "1111  kept.zip" "$ROOT/sums" &&
  grep -qx "$(sha256sum "$ROOT/assets/unlisted.zip" | cut -d' ' -f1)  unlisted.zip" "$ROOT/sums" &&
  grep -qx "$(sha256sum "$ROOT/files/Nx-1.2.3-android.apk" | cut -d' ' -f1)  Nx-1.2.3-android.apk" "$ROOT/sums" &&
  ! grep -q -e gone.zip -e latest.json "$ROOT/sums" && [ "$(wc -l < "$ROOT/sums")" = 10 ] &&
  pass existing_release || fail existing_release "$(cat "$ROOT/log" "$ROOT/out")"

built
run publish STATE=prerelease
ok existing_pre && ! logged "gh release edit" &&
  [ "$(line_of '^curl ')" -lt "$(line_of 'gh release upload v1.2.3 .*-latest.json')" ] &&
  logged "gh release upload v1.2.3 .*nx-latest.json .*sto-latest.json" &&
  pass existing_prerelease_keeps_its_flag || fail existing_prerelease_keeps_its_flag "$(cat "$ROOT/log" "$ROOT/out")"

run publish STATE=draft
ok draft && logged "gh release edit v1.2.3 --draft --target abc123$" && ! logged "--draft=false" &&
  [ ! -e "$ROOT/notes" ] && ! logged "^curl " &&
  [ "$(line_of 'gh release upload v1.2.3')" -lt "$(line_of 'gh release edit')" ] &&
  [ "$(line_of 'gh release edit')" -lt "$(line_of 'gh release upload v1.2.3 .*-latest.json')" ] &&
  pass existing_draft_stays_draft || fail existing_draft_stays_draft "$(cat "$ROOT/log" "$ROOT/out")"

run publish STATE=draft TAG_COMMIT=def456
ok draft_tag_elsewhere && grep -q "::warning::.*v1.2.3.*def456.*abc123" "$ROOT/out" &&
  logged "gh release edit v1.2.3 --draft --target abc123$" &&
  pass draft_with_a_tag_elsewhere || fail draft_with_a_tag_elsewhere "$(cat "$ROOT/log" "$ROOT/out")"

run publish STATE=draft TAG_COMMIT=abc123
ok draft_tag_here && ! grep -q "::warning::" "$ROOT/out" &&
  pass draft_with_a_tag_on_the_built_commit || fail draft_with_a_tag_on_the_built_commit "$(cat "$ROOT/out")"

run publish ANDROID_RESULT=failure ANDROID_BUILT=
[ "$RC" != 0 ] && [ ! -s "$ROOT/log" ] && pass one_app_failed || fail one_app_failed "$(cat "$ROOT/log" "$ROOT/out")"

rm "$ROOT"/files/*.msi "$ROOT"/files/*.zip
run publish WINDOWS_RESULT=failure
[ "$RC" != 0 ] && [ ! -s "$ROOT/log" ] && pass windows_failed || fail windows_failed "$(cat "$ROOT/log" "$ROOT/out")"
built

# The signed file is there, but the same app did not start in the emulator.
run publish ANDROID_CHECK_RESULT=failure
[ "$RC" != 0 ] && [ ! -s "$ROOT/log" ] && grep -q "failed: Android in the emulator" "$ROOT/out" &&
  pass android_check_failed || fail android_check_failed "$(cat "$ROOT/log" "$ROOT/out")"

rm "$ROOT"/files/*.apk
run publish ANDROID_BUILT=false
ok no_key && grep -q "::warning::.*no APK" "$ROOT/out" && logged "gh release create v1.2.3" &&
  pass no_signing_key || fail no_signing_key "$(cat "$ROOT/log" "$ROOT/out")"

rm "$ROOT"/files/*
run publish ANDROID_BUILT=false WINDOWS=false WINDOWS_RESULT=skipped
ok only_apk_no_key && [ ! -s "$ROOT/log" ] && pass only_android_without_key || fail only_android_without_key

built
run publish STATE=published DOWNLOAD=no
[ "$RC" != 0 ] && ! logged latest.json && pass files_not_downloadable || fail files_not_downloadable "$(cat "$ROOT/log")"

run publish STATE=broken
[ "$RC" != 0 ] && ! logged "gh release create" && ! logged "gh release upload" &&
  pass release_unreadable || fail release_unreadable "$(cat "$ROOT/log" "$ROOT/out")"

run publish NOTES=
[ "$RC" != 0 ] && ! logged "gh release create" && pass new_release_without_notes || fail new_release_without_notes

# No installer is released by itself (issue #948), of either architecture.
for name in Nx-1.2.3-Install.exe STO-1.2.3-windows-x86-Install.exe; do
  built
  echo exe > "$ROOT/files/$name"
  run publish
  [ "$RC" != 0 ] && grep -q "$name is never released" "$ROOT/out" && ! logged "release upload" && ! logged "release create" &&
    pass "installer_alone_is_refused $name" || fail "installer_alone_is_refused $name" "$(cat "$ROOT/log" "$ROOT/out")"
done

# A version built again over a release with the earlier Windows downloads: they and their digests go, after the upload,
# and the text that still names one is warned about. Another version keeps its own.
built
for name in Nx-1.2.3-windows-x64.msi Nx-1.2.3-Install.exe STO-1.2.3-windows-x64.msi STO-1.2.3-Install.exe \
  Nx-1.2.2-windows-x64.msi Nx-1.2.2-Install.exe; do
  echo old > "$ROOT/assets/$name"
done
printf '%s\n' "1111  Nx-1.2.3-windows-x64.msi" "2222  Nx-1.2.3-Install.exe" "3333  Nx-1.2.2-Install.exe" > "$ROOT/assets/SHA256SUMS.txt"
run publish STATE=published BODY='Windows: the file that ends in -windows-x64.msi'
ok old_downloads &&
  [ "$(ls "$ROOT/assets" | grep -c -e '1\.2\.3-windows-x64\.msi' -e '1\.2\.3-Install\.exe')" = 0 ] &&
  [ "$(grep -c -e '1\.2\.3-windows-x64\.msi' -e '1\.2\.3-Install\.exe' "$ROOT/sums")" = 0 ] &&
  [ -f "$ROOT/assets/Nx-1.2.2-windows-x64.msi" ] && [ -f "$ROOT/assets/Nx-1.2.2-Install.exe" ] &&
  grep -q "  Nx-1.2.2-Install.exe$" "$ROOT/sums" &&
  [ "$(line_of 'gh release upload v1.2.3')" -lt "$(line_of 'gh release delete-asset')" ] &&
  grep -q "::warning::.*still names a Windows file" "$ROOT/out" &&
  pass earlier_windows_downloads_are_removed || fail earlier_windows_downloads_are_removed "$(cat "$ROOT/log" "$ROOT/out" "$ROOT/sums")"

run publish STATE=published BODY='Windows: the file that ends in -windows.msi'
ok new_text && ! grep -q "::warning::" "$ROOT/out" && ! logged "release delete-asset" &&
  pass text_that_names_the_msi_is_not_warned_about || fail text_that_names_the_msi_is_not_warned_about "$(cat "$ROOT/out")"

# A run without Windows takes no Windows download away.
built
rm "$ROOT"/files/*.msi "$ROOT"/files/*.zip
echo old > "$ROOT/assets/Nx-1.2.3-windows-x64.msi"
run publish STATE=published WINDOWS=false WINDOWS_RESULT=skipped
ok android_only && ! logged "release delete-asset" && [ -f "$ROOT/assets/Nx-1.2.3-windows-x64.msi" ] &&
  pass android_alone_removes_nothing || fail android_alone_removes_nothing "$(cat "$ROOT/log" "$ROOT/out")"

# ---- one version built in two runs

manifest() { jq -r '.artifacts | keys | join(" ")' "$ROOT/assets/$1-latest.json"; }

built
rm "$ROOT"/files/*.msi "$ROOT"/files/*.zip
run publish WINDOWS=false WINDOWS_RESULT=skipped
ok first_run && [ "$(manifest nx)" = "android-apk" ] || fail android_first "$(cat "$ROOT/log" "$ROOT/out")"
rm "$ROOT"/files/*.apk
for app in Nx STO; do
  echo "$app msi" > "$ROOT/files/$app-1.2.3-windows.msi"
  echo "$app zip" > "$ROOT/files/$app-1.2.3-windows-x64.zip"
  echo "$app zip x86" > "$ROOT/files/$app-1.2.3-windows-x86.zip"
done
run publish STATE=draft ANDROID=false ANDROID_CHECK_RESULT=skipped ANDROID_RESULT=skipped ANDROID_BUILT=
ok second_draft_run && [ "$(manifest nx)" = "android-apk win-msi win-x64 win-x86" ] &&
  [ "$(manifest sto)" = "android-apk win-msi win-x64 win-x86" ] &&
  ! logged "^curl " &&
  pass windows_in_a_second_draft_run || fail windows_in_a_second_draft_run "$(cat "$ROOT/log" "$ROOT/out")"

run publish STATE=published ANDROID=false ANDROID_CHECK_RESULT=skipped ANDROID_RESULT=skipped ANDROID_BUILT=
ok second_run && [ "$(manifest nx)" = "android-apk win-msi win-x64 win-x86" ] &&
  [ "$(manifest sto)" = "android-apk win-msi win-x64 win-x86" ] &&
  logged "^curl .*/Nx-1.2.3-android.apk" &&
  pass windows_in_a_second_run || fail windows_in_a_second_run "$(cat "$ROOT/log" "$ROOT/out")"

built
rm "$ROOT"/files/*.apk
run publish ANDROID=false ANDROID_CHECK_RESULT=skipped ANDROID_RESULT=skipped ANDROID_BUILT=
ok windows_first && [ "$(manifest sto)" = "win-msi win-x64 win-x86" ] || fail windows_first "$(cat "$ROOT/log" "$ROOT/out")"
rm "$ROOT"/files/*
for app in Nx STO; do echo "$app apk" > "$ROOT/files/$app-1.2.3-android.apk"; done
run publish STATE=published WINDOWS=false WINDOWS_RESULT=skipped
ok android_second && [ "$(manifest sto)" = "android-apk win-msi win-x64 win-x86" ] &&
  logged "download v1.2.3 --pattern STO-1.2.3-windows-x86.zip" &&
  pass android_in_a_second_run || fail android_in_a_second_run "$(cat "$ROOT/log" "$ROOT/out")"

built
rm "$ROOT"/files/*.msi "$ROOT"/files/*.zip
echo old > "$ROOT/assets/Nx-1.2.2-windows-x64.msi"
run publish STATE=published WINDOWS=false WINDOWS_RESULT=skipped
ok other_version && [ "$(manifest nx)" = "android-apk" ] && ! logged "download v1.2.3 --pattern Nx-1.2.3" &&
  pass other_version_is_not_taken || fail other_version_is_not_taken "$(cat "$ROOT/log" "$ROOT/out")"

built
rm "$ROOT"/files/*.apk
echo changed > "$ROOT/assets/Nx-1.2.3-android.apk"
echo "1111  Nx-1.2.3-android.apk" > "$ROOT/assets/SHA256SUMS.txt"
run publish STATE=published ANDROID=false ANDROID_CHECK_RESULT=skipped ANDROID_RESULT=skipped
[ "$RC" != 0 ] && grep -q "does not match SHA256SUMS" "$ROOT/out" && ! logged latest.json &&
  pass held_file_must_match || fail held_file_must_match "$(cat "$ROOT/log" "$ROOT/out")"

# ---- summary

run summary-apps FILES='| a.zip | 1 | `sha256:00` |'
ok summary_apps && grep -q "abc123" "$ROOT/summary" && grep -q "a.zip" "$ROOT/summary" &&
  pass summary_apps || fail summary_apps "$(cat "$ROOT/summary" "$ROOT/out")"

run summary-apps APPS_RESULT=failure
ok summary_none && grep -q "No file was put on a release (apps: failure)" "$ROOT/summary" && pass summary_none || fail summary_none

run summary-images OWNER=Acme MATRIX='["host"]' IMAGES_RESULT=success
ok summary_images && grep -q "abc123" "$ROOT/summary" && grep -q "ghcr.io/acme/nx-host:1.2.3" "$ROOT/summary" &&
  pass summary_images || fail summary_images "$(cat "$ROOT/summary" "$ROOT/out")"

if [ "$failures" -ne 0 ]; then
  echo "$failures test(s) failed"
  exit 1
fi
echo "All release tests passed"
