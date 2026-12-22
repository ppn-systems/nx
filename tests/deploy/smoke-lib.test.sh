#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# The service discovery of the smoke tests: a service on a given image is found however the reference is written.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=smoke-lib.sh
source "$here/smoke-lib.sh"
# Last, so that its fail() replaces the one for a running stack.
# shellcheck source=lib.sh
source "$here/lib.sh"

# What `docker compose config` prints, cut down to what the discovery reads.
rendered() {
  cat <<'YML'
name: nx
services:
  by-tag:
    image: ghcr.io/ppn-systems/nx-host:1.2.3
  by-digest:
    image: ghcr.io/ppn-systems/nx-host@sha256:0000
  untagged:
    image: ghcr.io/ppn-systems/nx-host
  other:
    environment:
      image: ghcr.io/ppn-systems/nx-host
    image: ghcr.io/ppn-systems/nx-host-tools
networks:
  default:
    image: ghcr.io/ppn-systems/nx-host
YML
}

t_finds_a_service_by_tag_digest_and_untagged_reference() {
  assert_eq "$(rendered | services_with_image '^ghcr[.]io/ppn-systems/nx-host([:@]|$)')" "by-digest by-tag untagged "
}

t_leaves_out_the_excluded_images() {
  assert_eq "$(rendered | services_with_image '^ghcr[.]io/ppn-systems/nx-' '^ghcr[.]io/ppn-systems/nx-host([:@]|$)')" "other "
}

run_tests
