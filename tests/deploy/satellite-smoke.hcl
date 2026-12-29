# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# The images of the satellite smoke test, built at the same time by the CI job (docker buildx bake, from the repository
# root): the Host image, which only runs migrate-init there, and one per satellite of tests/deploy/satellite-smoke.sh.
# CiTestShardTests compares the two lists. These builds are also the Native AOT publish of each satellite in a PR.

# Set by CI on a push: only a push writes the cache, to keep it small.
variable "CACHE_WRITE" {
  default = "false"
}

group "default" {
  targets = ["host", "satellite"]
}

# Read what the Host smoke job and Server images cached; write nothing.
target "host" {
  context    = "."
  dockerfile = "deploy/docker/host.Dockerfile"
  tags       = ["nx-host:smoke"]
  cache-from = ["type=gha,scope=host-smoke", "type=gha,scope=host"]
}

# Cached as the Host image is, and what a run of Server images started by hand on master cached is read too.
target "satellite" {
  name = service
  matrix = {
    service = ["connector-messenger", "connector-zalo", "fcm", "sidecar"]
  }
  context    = "."
  dockerfile = "deploy/docker/${service}.Dockerfile"
  tags       = ["nx-${service}:smoke"]
  cache-from = ["type=gha,scope=satellite-smoke-${service}", "type=gha,scope=${service}"]
  cache-to   = CACHE_WRITE == "true" ? ["type=gha,mode=max,scope=satellite-smoke-${service}"] : []
}
