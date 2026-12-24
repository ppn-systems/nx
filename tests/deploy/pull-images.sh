#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Pulls the images a CI job's tests need before they run, with several tries each: Testcontainers pulls only when the
# first test needs an image and does not try again, so one refusal by the registry failed a whole job. An image that is
# already present is left alone, and so does Testcontainers (its default pull policy is "missing"). An image that is not
# named here is pulled by Testcontainers as before.
#
# Usage: pull-images.sh [--reaper] IMAGE...
#   --reaper  also pulls the resource reaper of the Testcontainers package the tests were built with. Its tag is read
#             from the built Testcontainers.dll, so a package update needs no edit here.
set -euo pipefail

attempts="${PULL_ATTEMPTS:-5}"
delay="${PULL_DELAY:-10}"
build_output="${PULL_BUILD_OUTPUT:-$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)/artifacts/bin}"

# The reference is a UTF-16 literal in the assembly: without the zero bytes it reads as text.
reaper_image() {
  local dll
  dll="$(find "$build_output" -name Testcontainers.dll -print -quit 2>/dev/null)" || true
  [ -n "$dll" ] || return 0
  tr -d '\000' < "$dll" | LC_ALL=C grep -aoE 'testcontainers/ryuk:[0-9]+(\.[0-9]+)+' | sed -n 1p || true
}

pull() {
  local image="$1" try wait="$delay"
  if docker image inspect "$image" > /dev/null 2>&1; then
    echo "present: $image"
    return 0
  fi
  for ((try = 1; try <= attempts; try++)); do
    if docker pull --quiet "$image"; then
      echo "pulled: $image (try $try of $attempts)"
      return 0
    fi
    if [ "$try" -lt "$attempts" ]; then
      echo "pull of $image failed (try $try of $attempts); next try in ${wait}s" >&2
      sleep "$wait"
      wait=$((wait * 2))
    fi
  done
  echo "::error::could not pull $image: all $attempts tries failed. The registry refused or did not answer; run the job again later." >&2
  return 1
}

images=()
for arg in "$@"; do
  if [ "$arg" = --reaper ]; then
    reaper="$(reaper_image)"
    if [ -n "$reaper" ]; then
      images+=("$reaper")
    else
      echo "::warning::no reaper reference found in a Testcontainers.dll under $build_output; Testcontainers will pull it itself"
    fi
  else
    images+=("$arg")
  fi
done

for image in "${images[@]}"; do
  pull "$image"
done
