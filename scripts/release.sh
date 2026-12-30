#!/usr/bin/env bash
# What the workflows packages.yml (apps) and images.yml (server images) decide, in one place so that it can be tested
# (scripts/release.test.sh).
#
#   release.sh plan-images      the version and the images a run builds
#   release.sh summary-images   writes the summary of that run
#   release.sh plan-apps        the version, the apps and brands a run builds, and whether that is a prerelease
#   release.sh publish          puts the apps on the release of the version, with the update manifests on an official one
#   release.sh summary-apps     writes the summary of that run
#
# Every command takes its values from the environment, as the workflow sets them, and runs at the repository root.
set -euo pipefail

die() {
  echo "::error::$*" >&2
  exit 1
}

output() { echo "$1=$2" >> "$GITHUB_OUTPUT"; }

check_version() {
  [[ "$1" =~ ^[0-9A-Za-z][0-9A-Za-z._-]{0,127}$ ]] || die "Invalid version '$1'"
}

plan_images() {
  local version image matrix
  if [ "$EVENT_NAME" = release ]; then
    version="${RELEASE_TAG#v}" image=all
  else
    version="${INPUT_VERSION#v}" image="${INPUT_IMAGE:-all}"
  fi
  check_version "$version"

  matrix="$(jq -c --arg s "$image" 'map(select($s == "all" or . == $s))' <<<"$ALL_SERVICES")"
  [ "$matrix" != '[]' ] || die "No image is called '$image'"

  output version "$version"
  output matrix "$matrix"
}

plan_apps() {
  local version tag android windows brand asked prerelease brands_matrix
  if [ "$EVENT_NAME" = "release" ]; then
    tag="$RELEASE_TAG"
    version="${RELEASE_TAG#v}"
    android=true windows=true brand="" asked="$RELEASE_PRERELEASE"
  else
    version="${INPUT_VERSION#v}"
    tag="v$version"
    android="$INPUT_ANDROID" windows="$INPUT_WINDOWS" asked="$INPUT_PRERELEASE"
    brand="${INPUT_BRAND:-}"
    brand="${brand,,}"
  fi

  check_version "$version"
  [[ "$brand" =~ ^([a-z0-9]+(-[a-z0-9]+)*)?$ ]] || die "Invalid brand '$brand'"
  if [ "$android" != true ] && [ "$windows" != true ]; then
    die "Nothing is selected: tick android or windows"
  fi

  # The Windows program carries its version, and .NET takes no other form. Said here, before anything is published.
  if [ "$windows" = true ] && [[ ! "$version" =~ ^[0-9]{1,4}(\.[0-9]{1,4}){1,3}(-[0-9A-Za-z]+([.-][0-9A-Za-z]+)*)?$ ]]; then
    die "The Windows app needs a version like 1.2.3 or 1.2.3-rc.1, not '$version'"
  fi

  # The one answer to "is it a prerelease": for the release and the update manifests.
  prerelease=false
  if [ "$asked" = true ] || [[ "$version" == *-* ]]; then
    prerelease=true
  fi

  # A test build would replace the files under the official release and take Latest away from it.
  if [ "$EVENT_NAME" != release ] && [ "$prerelease" = true ]; then
    local state error
    error="$(mktemp)"
    if state="$(gh release view "$tag" --json isDraft,isPrerelease 2> "$error")"; then
      [ "$(jq -r '.isDraft or .isPrerelease' <<<"$state")" = true ] ||
        die "$tag is already an official release: use a new version, or untick prerelease to build it again"
    else
      grep -q "release not found" "$error" || die "Cannot read release $tag: $(cat "$error")"
    fi
  fi

  if [ -n "$brand" ]; then
    brands_matrix="$(jq -cn --arg b "$brand" '[$b]')"
  else
    local brands=("nx") json slug
    for json in brands/*/brand.json; do
      [ -f "$json" ] || continue
      slug="$(basename "$(dirname "$json")")"
      [ "$slug" = "nx" ] || brands+=("$slug")
    done
    brands_matrix="$(printf '%s\n' "${brands[@]}" | jq -R . | jq -cs .)"
  fi

  output version "$version"
  output tag "$tag"
  output prerelease "$prerelease"
  output android "$android"
  output windows "$windows"
  output brand "$brand"
  output brands_matrix "$brands_matrix"
}

digest_of() { sha256sum "$1" | cut -d' ' -f1; }

# Writes SHA256SUMS.txt over every app file the release will hold: those uploaded now and those that stay. The update
# manifests are left out: they are written after it.
# $1: the release as `gh release view` gave it, or empty. $2: the file to write. Then the files to upload.
# The files of the release that are about to be removed (RETIRED, one a line) are left out.
checksums() {
  local state="$1" target="$2" file name hash
  shift 2
  local -A lines=() listed=()
  for file in "$@"; do
    lines["$(basename "$file")"]="$(digest_of "$file")"
  done

  if [ -n "$state" ]; then
    local assets old="$work/old"
    mkdir -p "$old"
    assets="$(jq -r '.assets[].name' <<<"$state")"
    while IFS= read -r name; do
      if [ "$name" = SHA256SUMS.txt ]; then
        gh release download "$TAG" --pattern SHA256SUMS.txt --dir "$old" --clobber
        while read -r hash file; do
          listed["${file#\*}"]="$hash"
        done < "$old/SHA256SUMS.txt"
      fi
    done <<<"$assets"
    while IFS= read -r name; do
      if [ -z "$name" ] || [ "$name" = SHA256SUMS.txt ] || [[ "$name" == *-latest.json ]] || [ -n "${lines[$name]:-}" ] ||
        grep -qxF -- "$name" <<<"$RETIRED"; then
        continue
      fi
      if [ -n "${listed[$name]:-}" ]; then
        lines["$name"]="${listed[$name]}"
      else
        gh release download "$TAG" --pattern "$name" --dir "$old" --clobber
        lines["$name"]="$(digest_of "$old/$name")"
      fi
    done <<<"$assets"
  fi

  for name in "${!lines[@]}"; do
    printf '%s  %s\n' "${lines[$name]}" "$name"
  done | LC_ALL=C sort -k2 > "$target"
}

# Nobody who updates an app is signed in: a manifest must not name a file they cannot fetch.
downloadable() {
  local file url
  for file in "$@"; do
    url="https://github.com/${GH_REPO}/releases/download/${TAG}/$(basename "$file")"
    curl --fail --silent --show-error --location --range 0-0 --output /dev/null \
      --retry 5 --retry-delay 5 --retry-all-errors "$url" ||
      die "$url cannot be downloaded without signing in: no update manifest is published"
  done
}

# Puts into $1 every app file of this version that the release holds for the brands of this run: those uploaded now
# and those an earlier run put there, which are downloaded and checked against SHA256SUMS.txt ($3). A manifest
# names all of them: built from this run's files alone, it would drop the app another run built.
# $2: the release as `gh release view` gave it before the upload, or empty. Then the files of this run.
app_files() {
  local target="$1" state="$2" sums="$3" brand app_name ext name expected assets=""
  shift 3
  mkdir -p "$target"
  cp "$@" "$target/"
  [ -n "$state" ] || return 0
  assets="$(jq -r '.assets[].name' <<<"$state")"
  for brand in $(jq -r '.[]' <<<"$BRANDS_MATRIX"); do
    app_name="$(app_name_of "$brand")"
    for ext in -windows-x64.zip -windows.msi -windows-x86.zip -android.apk; do
      name="${app_name}-${VERSION}${ext}"
      if [ -f "$target/$name" ] || ! grep -qxF -- "$name" <<<"$assets"; then
        continue
      fi
      gh release download "$TAG" --pattern "$name" --dir "$target" --clobber
      expected="$(awk -v name="$name" '$2 == name { print $1 }' "$sums")"
      [ "$(digest_of "$target/$name")" = "$expected" ] ||
        die "$name on release $TAG does not match SHA256SUMS.txt: no update manifest is published"
    done
  done
}

# The names of the release's earlier Windows downloads of this version, for each brand whose one MSI is among the files
# of this run: that MSI takes their place. Another version is never touched. $1: the release as `gh release view` gave
# it. Then the files of this run.
retired_files() {
  local state="$1" file name suffix
  shift
  [ -n "$state" ] || return 0
  for file in "$@"; do
    [[ "$file" == *-windows.msi ]] || continue
    name="$(basename "$file" -windows.msi)"
    for suffix in -windows-x64.msi -Install.exe; do
      jq -r '.assets[].name' <<<"$state" | grep -xF -- "${name}${suffix}" || true
    done
  done
}

app_name_of() {
  if [ "$1" = "nx" ]; then
    echo "Nx"
  else
    grep -oP '(?<=<BrandAssemblyName>)[^<]+' "brands/$1/brand.props"
  fi
}

# Apps read releases/latest/download/<brand>-latest.json, which GitHub serves from the newest official release.
# $1: the directory with the app files of the version.
publish_manifests() {
  local apps="$1"
  local dir="$work/manifests" brand app_name file key ext
  local manifests=() artifact_args
  mkdir -p "$dir"
  if [ -n "${RELEASE_MANIFEST_SIGNING_KEY_PEM:-}" ]; then
    python3 -m pip install --quiet cryptography
  fi
  for brand in $(jq -r '.[]' <<<"$BRANDS_MATRIX"); do
    app_name="$(app_name_of "$brand")"
    artifact_args=()
    # manifest key | name of the file after <App>-<version>
    while IFS='|' read -r key ext; do
      file="$apps/${app_name}-${VERSION}${ext}"
      [ -f "$file" ] || continue
      artifact_args+=(--artifact "${key}=${file}|https://github.com/${GH_REPO}/releases/download/${TAG}/$(basename "$file")")
    done <<'TARGETS'
win-x64|-windows-x64.zip
win-msi|-windows.msi
win-x86|-windows-x86.zip
android-apk|-android.apk
TARGETS
    if [ "${#artifact_args[@]}" -gt 0 ]; then
      python3 scripts/build-release-manifest.py --generate \
        --brand "$brand" \
        --version "$VERSION" \
        --release-notes-url "https://github.com/${GH_REPO}/releases/tag/${TAG}" \
        "${artifact_args[@]}" \
        --output "$dir/${brand}-latest.json"
      manifests+=("$dir/${brand}-latest.json")
    fi
  done

  [ "${#manifests[@]}" -gt 0 ] || return 0
  gh release upload "$TAG" "${manifests[@]}" --clobber
}

# The files of this run are from GITHUB_SHA. Says so when the tag of the release is already on another commit.
warn_of_another_commit() {
  local refs commit
  refs="$(gh api "repos/${GH_REPO}/git/matching-refs/tags/${TAG}" --jq '.[].ref')"
  grep -qxF -- "refs/tags/${TAG}" <<<"$refs" || return 0
  commit="$(gh api "repos/${GH_REPO}/commits/tags/${TAG}" --jq .sha)"
  if [ "$commit" != "$GITHUB_SHA" ]; then
    echo "::warning::Tag $TAG stays on commit $commit, but the files of this run were built from commit $GITHUB_SHA"
  fi
}

publish() {
  local failed=()
  if [ "$ANDROID" = true ] && [ "$ANDROID_CHECK_RESULT" != success ]; then failed+=("Android in the emulator"); fi
  if [ "$ANDROID" = true ] && [ "$ANDROID_RESULT" != success ]; then failed+=("Android"); fi
  if [ "$WINDOWS" = true ] && [ "$WINDOWS_RESULT" != success ]; then failed+=("Windows"); fi
  [ "${#failed[@]}" -eq 0 ] ||
    die "Nothing is put on the release: every selected app must have been built, and this failed: ${failed[*]}"

  shopt -s nullglob
  local files=("$FILES_DIR"/*.apk "$FILES_DIR"/*.zip "$FILES_DIR"/*.msi)
  # An installer reaches a computer through the MSI only: by itself it would run a library laid beside it (issue #948).
  local file
  for file in "$FILES_DIR"/*.exe; do
    die "Nothing is put on the release: $(basename "$file") is never released by itself"
  done
  if [ "${#files[@]}" -eq 0 ]; then
    if [ "$WINDOWS" != true ] && [ "$ANDROID_BUILT" != true ]; then
      echo "::warning::No app to release: the Android app has no signing key"
      return 0
    fi
    die "No release files found in $FILES_DIR"
  fi
  if [ "$ANDROID" = true ] && [ "$ANDROID_BUILT" != true ]; then
    echo "::warning::Release $TAG gets no APK: the Android app has no signing key"
  fi

  work="$(mktemp -d "${RUNNER_TEMP:-/tmp}/release.XXXXXX")"

  # "release not found" is the only failure that means there is none: on any other, creating one would be a guess.
  local state=""
  if ! state="$(gh release view "$TAG" --json isDraft,isPrerelease,assets,body 2> "$work/view.err")"; then
    grep -q "release not found" "$work/view.err" || die "Cannot read release $TAG: $(cat "$work/view.err")"
    state=""
  fi

  local sums="$work/SHA256SUMS.txt"
  RETIRED="$(retired_files "$state" "${files[@]}")"
  checksums "$state" "$sums" "${files[@]}"

  local flags=(--prerelease=false --latest)
  if [ "$PRERELEASE" = true ]; then
    flags=(--prerelease --latest=false)
  fi

  if [ -z "$state" ]; then
    [ -n "${NOTES:-}" ] || die "Release $TAG does not exist and there are no notes for it (job notes)"
    printf '%s\n' "$NOTES" > "$work/notes.md"
    gh release create "$TAG" "${files[@]}" "$sums" --title "$TAG" --target "$GITHUB_SHA" \
      --notes-file "$work/notes.md" "${flags[@]}"
  else
    gh release upload "$TAG" "${files[@]}" "$sums" --clobber
    if [ "$(jq -r .isDraft <<<"$state")" = true ]; then
      # Its notes stay. --target places a tag that does not exist yet; one that does stays where it is.
      warn_of_another_commit
      gh release edit "$TAG" --draft=false --target "$GITHUB_SHA" "${flags[@]}"
    elif [ "$(jq -r .isPrerelease <<<"$state")" != "$PRERELEASE" ]; then
      gh release edit "$TAG" "${flags[@]}"
    fi
  fi

  # After the upload, so that there is never a moment without a Windows download.
  local name
  while IFS= read -r name; do
    [ -z "$name" ] || gh release delete-asset "$TAG" "$name" --yes
  done <<<"$RETIRED"
  if [ -n "$state" ] && [[ " ${files[*]} " == *-windows.msi\ * ]] &&
    jq -r '.body // ""' <<<"$state" | grep -q -e '-windows-x64\.msi' -e '-Install\.exe'; then
    echo "::warning::The text of release $TAG still names a Windows file it no longer offers: name the file that ends in -windows.msi only"
  fi

  {
    echo "files<<FILES"
    local file
    for file in "${files[@]}" "$sums"; do
      echo "| $(basename "$file") | $(stat -c %s "$file") | \`sha256:$(digest_of "$file")\` |"
    done
    echo "FILES"
  } >> "$GITHUB_OUTPUT"

  if [ "$PRERELEASE" != true ]; then
    app_files "$work/apps" "$state" "$sums" "${files[@]}"
    downloadable "$work/apps"/*
    publish_manifests "$work/apps"
  fi
}

summary_apps() {
  {
    echo "## Apps $VERSION"
    echo
    echo "- Commit: \`$GITHUB_SHA\`"
    echo "- Prerelease: $PRERELEASE"
    echo
    if [ -n "${FILES:-}" ]; then
      echo "| File | Bytes | Digest |"
      echo "|:--|--:|:--|"
      echo "$FILES"
    else
      echo "No file was put on a release (apps: ${APPS_RESULT:-skipped})."
    fi
  } >> "$GITHUB_STEP_SUMMARY"
}

summary_images() {
  {
    echo "## Server images $VERSION"
    echo
    echo "- Commit: \`$GITHUB_SHA\`"
    echo "- Build: $IMAGES_RESULT"
    echo
    local service
    for service in $(jq -r '.[]' <<<"$MATRIX"); do
      echo "- \`ghcr.io/${OWNER,,}/nx-${service}:${VERSION}\`"
    done
  } >> "$GITHUB_STEP_SUMMARY"
}

case "${1:-}" in
  plan-images) plan_images ;;
  summary-images) summary_images ;;
  plan-apps) plan_apps ;;
  publish) publish ;;
  summary-apps) summary_apps ;;
  *) die "Usage: release.sh plan-images|summary-images|plan-apps|publish|summary-apps" ;;
esac
