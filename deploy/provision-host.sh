#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Idempotent host provisioning, run ON the deploy host over stdin by .github/workflows/deploy.yml:
#   ssh nx-deploy "bash -s -- '<deploy_path>'" < deploy/provision-host.sh
# Installs Docker / creates swap only when passwordless sudo exists. Receives and prints no secrets.
set -euo pipefail

deploy_path="${1:?usage: provision-host.sh <deploy_path>}"
me="$(id -un)"

can_sudo() { sudo -n true >/dev/null 2>&1; }

# --- Docker + compose plugin -------------------------------------------------
if docker --version >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; then
  docker --version
  docker compose version
else
  if can_sudo; then
    curl -fsSL https://get.docker.com | sudo sh
    sudo usermod -aG docker "$me"
    echo "Docker installed; re-run the deploy (new group membership)" >&2
    exit 1
  fi
  echo "Docker or the compose plugin is missing and passwordless sudo is not available; follow docs/deploy/host-hardening.md section 1" >&2
  exit 1
fi

# --- Deploy path -------------------------------------------------------------
if [ -e "$deploy_path" ]; then
  owner="$(stat -c %U -- "$deploy_path")"
  if [ "$owner" != "$me" ]; then
    echo "Deploy path is not owned by the deploy user; fix ownership by hand (see docs/deploy/host-hardening.md)" >&2
    exit 1
  fi
else
  parent="$(dirname -- "$deploy_path")"
  if [ -w "$parent" ]; then
    mkdir -p -- "$deploy_path"
  elif can_sudo; then
    sudo mkdir -p -- "$deploy_path"
    sudo chown "$me": -- "$deploy_path"
  else
    echo "Cannot create the deploy path and passwordless sudo is not available; follow docs/deploy/host-hardening.md section 1" >&2
    exit 1
  fi
fi

# --- Swap (advisory) ---------------------------------------------------------
if [ -z "$(swapon --show 2>/dev/null || true)" ]; then
  if can_sudo; then
    swap_gb="${NX_SWAP_GB:-2}"
    fstab="${NX_FSTAB:-/etc/fstab}"
    sudo fallocate -l "${swap_gb}G" /swapfile || sudo dd if=/dev/zero of=/swapfile bs=1M count="$((swap_gb * 1024))"
    sudo chmod 600 /swapfile
    sudo mkswap /swapfile
    sudo swapon /swapfile
    if ! grep -qE '^[^#]*[[:space:]]/swapfile[[:space:]]' "$fstab" 2>/dev/null; then
      printf '/swapfile none swap sw 0 0\n' | sudo tee -a "$fstab" >/dev/null
    fi
  else
    echo "warning: no swap configured and passwordless sudo is not available; continuing" >&2
  fi
fi
echo "Host provisioning OK"
