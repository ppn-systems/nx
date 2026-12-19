# 142 — Deploy over direct SSH (no Cloudflare Access) with a pinned host key, short-lived GHCR login, disk guard, host provisioning and a Docker-free gate test

> **Coordinator decisions (2026-12-19):**
> 1. **Provisioning:** keep the design. Install Docker and create swap only when `sudo -n` works; otherwise fail with a pointer to `host-hardening.md`. The hardened deploy user has no sudo by default.
> 2. **GHCR access:** keep `GHCR_PULL_TOKEN` as an optional fallback. `GITHUB_TOKEN` is the default.
> 3. **SSH port:** default 22 with key-only auth and fail2ban documented. `DEPLOY_PORT` is optional.
> 4. **Merge order:** 139 → **142** → 143. 143, the backups prompt, plugs into your `pre_deploy_backup_hook` and target argument. 141 may land before you: if `origin/master` moved, merge it and keep both sides' env keys.

> **Type:** ci
> **Scope:** `shared: deploy` (`.github/workflows/deploy.yml`, `deploy/*.sh`, deploy docs/bootstrap, architecture tests)
> **Depends on:** 139 (rewrites `deploy/remote-deploy.sh` and `MessengerDeploymentWiringTests.cs`; MUST merge first — re-derive every line number below after 139 merges)
> **Declared paths:**
> - `.github/workflows/deploy.yml`
> - `.github/workflows/packages.yml`
> - `.github/workflows/ci.yml`
> - `deploy/remote-deploy.sh`
> - `deploy/deploy-lib.sh`
> - `deploy/provision-host.sh`
> - `deploy/remote-deploy.test.sh`
> - `docs/deploy/secrets-and-variables.md`
> - `docs/deploy/host-hardening.md`
> - `docs/deploy/cloudflare-tunnel.md`
> - `docs/deploy/README.md`
> - `scripts/gh-bootstrap-environments.sh`
> - `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/DeployHardeningTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MessengerDeploymentWiringTests.cs`

## Context

Staging and production deploy today by SSH tunnelled through Cloudflare Access (`cloudflared access ssh` as `ProxyCommand`, service token `CF_ACCESS_CLIENT_ID/SECRET`), with `StrictHostKeyChecking accept-new` on an ephemeral runner (every run trusts whatever host key answers), a long-lived GHCR PAT left in `~/.docker/config.json`, no disk check, and gate/rollback logic that can only run against a real host. Owner decision for this prompt: **deploy over direct SSH to the host, no Cloudflare Access**, modelled on the sibling project `/home/user/atmosos` (read-only reference: `.github/workflows/deploy-server.yml` ~455-1085, `deploy/health-gate.sh`, `deploy/health-gate.test.sh`; adapt ideas, copy none of its names, paths, ADR numbers or opcodes). The Cloudflare **Tunnel** stays for application traffic (`ws.`, `files.`); only the SSH part is dropped. Database backups are out of scope (prompt 143); this prompt only leaves a named hook point.

## Findings

Line numbers: `deploy.yml`/`packages.yml` from `origin/master`; `remote-deploy.sh` and docs/tests from `origin/fix/139-deploy-disable-connector-stops-and-rollback-profiles` (post-139 shape). **Re-derive after 139 merges.**

Cloudflare Access SSH (to remove):
- Verified: cloudflared pinned/installed and used as `ProxyCommand` — `.github/workflows/deploy.yml:40` (`CLOUDFLARED_RELEASE`), `:155-161` (install step), `:177` (`ProxyCommand cloudflared access ssh … --id … --secret …`).
- Verified: secrets `CF_ACCESS_CLIENT_ID`/`CF_ACCESS_CLIENT_SECRET` — `deploy.yml:44-45,106`; `scripts/gh-bootstrap-environments.sh:12-13`; `docs/deploy/secrets-and-variables.md:28-29,98-99`; `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs:28` (`s_deployOnlyKeys`).
- Verified: SSH variables `DEPLOY_SSH_HOST`, `DEPLOY_SSH_USER`, secret `DEPLOY_SSH_PRIVATE_KEY` — `deploy.yml:43,63-64,106-108,167-172`; `secrets-and-variables.md:27,53-54,97,123-124`; `gh-bootstrap-environments.sh:11,32-33`; `DeploymentConfigParityTests.cs:28-29`.
- Verified: Cloudflare doc sections that exist only for SSH: line 3 ("Không mở cổng inbound nào"), table row 16 (`ssh-<env>` host-level connector), the host-connector sentence in line 18, §3 Access cho SSH (`:20-22`), §4 Service token (`:24-26`), §5 Bootstrap host (`:28-38`, to be moved into the new hardening doc), the `ssh -o ProxyCommand` test line (`:43`) and the "xem mục 7" cross-reference at `:45` — `docs/deploy/cloudflare-tunnel.md`. `docs/deploy/README.md:16` says "SSH qua Cloudflare Access". `MessengerDeploymentWiringTests.CloudflareDoc_DocumentsWebhookRouteWithoutAccess` pins only `/webhooks/facebook`, `files.<domain>`, `NX_MESSENGER_PAGE_TOKENS`, `NX_OMNICHANNEL_CONNECTORS` — those sections must survive.
- Verified: `CLOUDFLARE_TUNNEL_TOKEN` (compose `cloudflared` service) and `CLOUDFLARE_API_TOKEN` (reserved) are NOT SSH-related and stay.

Host key / SSH:
- Verified: `StrictHostKeyChecking accept-new`, `UserKnownHostsFile ~/.ssh/known_hosts` (empty on a fresh runner) — `deploy.yml:175-176`. The config is built with an unquoted heredoc from variable values (`:169-178`), so a hostname/user containing whitespace or newlines would inject ssh options; values must be validated.
- Reference: atmosos connects with `appleboy/ssh-action@v1`/`scp-action@v1.0.0` (tag-pinned, not SHA) using per-environment secrets (`PROD_HOST`, `STAGING_HOST`, `*_SSH_KEY`) and its own comment admits `accept-new` first-contact trust (`deploy-server.yml:1108`). Nx goes one step further: plain `ssh`/`scp` with a pinned `known_hosts` and `StrictHostKeyChecking yes` (no third-party action, no SHA-pin question, host key verified on every run). `ssh-keyscan` cannot be used through a proxy, but with direct SSH it works straight from a trusted machine.

GHCR / disk / gate:
- Verified: `docker login ghcr.io` and no `docker logout` anywhere; token persists in `~/.docker/config.json` — `deploy/remote-deploy.sh:29-32`. `.ghcr-login` is deleted only after a successful login, `.env.fragment` only after the upsert loop (`:26-32`); a failed login leaves the token file on the host. No trap.
- Verified: token is the long-lived classic PAT `GHCR_PULL_TOKEN` (required) — `deploy.yml:47,107,205-206`; `secrets-and-variables.md:31,101`; `gh-bootstrap-environments.sh:15`.
- Verified: images are pushed by this repo's `packages.yml` with `GITHUB_TOKEN` + `packages: write` (`packages.yml:73-91`) and every Dockerfile has `org.opencontainers.image.source` (e.g. `deploy/docker/host.Dockerfile:33`), so GHCR packages are linked to the repo. `deploy.yml` top-level `permissions` is `contents: read` only (`:26-27`) and the staging call grants only `contents: read` (`packages.yml:128-138`); a called workflow cannot exceed its caller, so `packages: read` must be added in both.
- Suspected: repo `GITHUB_TOKEN` with `packages: read` can pull `ghcr.io/ppn-systems/nx-*`. Check = first staging deploy after merge with `GHCR_PULL_TOKEN` unset. If GHCR answers `denied`, grant the repository Read under each package's "Manage Actions access", or keep the PAT fallback.
- Verified: no prune / free-space check before pull (`compose pull` is first in `deploy_stack`, `remote-deploy.sh:113`); gate and rollback are inline (`healthy` `:82-98`, `gate` `:100-106`, rollback block `:122-139`) and call `docker` directly.
- Verified: `MessengerDeploymentWiringTests` pins literals of `remote-deploy.sh` that the refactor must keep (`resolve_profiles` line before the first line containing `compose pull`, `if deploy_stack` line, `Rolling back to`, `\n  cp .env.previous .env\n`, `\n  resolve_profiles\n`, `deploy_stack && gate`, 5th line = `set -euo pipefail`, `FunctionBody` formatting `name() {`) — `MessengerDeploymentWiringTests.cs:111-176`. `DeployScripts_NeverTraceOrEchoConfiguration` bans `set -x`, `xtrace`, `bash -x` in `remote-deploy.sh` and `deploy.yml` (`:240-251`).
- Verified: `concurrency: group: deploy-${{ inputs.target }}`, `cancel-in-progress: false`, `timeout-minutes: 20` already exist (`deploy.yml:29-31,37`); do not duplicate.
- Verified: version check accepts `latest` (`deploy.yml:102`), and `packages.yml:110-112` publishes `latest`.
- Verified: CI `light` shard is `expected: 6` (one `Passed!` per project; `ci.yml:87-89,127-131`), so extra `[Fact]`s in the architecture project change nothing; a plain shell step is not a `Passed!` line. `ci.yml`'s filter treats `deploy/**` and `ci.yml` as code, and ignores `docs/` and `deploy.yml`/`packages.yml` (`ci.yml:57`).
- Reference (atmosos): `permissions: packages: read` + `GITHUB_TOKEN` docker login then `docker logout` (`deploy-server.yml:316-319,1004,1061`); PREV_TAG captured before change (`:1001`); `df -Pk /var/lib/docker` 2 GiB guard with plain-language error (`:1029-1032`); idempotent host provision incl. Docker + compose plugin check/install and 2 GiB swapfile with idempotent fstab line (`:455-540`); old-image prune after success (`:1081`); gate extracted and unit-tested in CI (`deploy/health-gate.test.sh`, `ci.yml:1271`). atmosos's test uses real Docker; Nx's must NOT (stubs on `PATH`).

## Tasks

Order matters; each leaves the tree buildable. After 139 merges find anchors by function/step name, not line number.

### Task 1 — Direct SSH, Cloudflare Access removed (`deploy.yml`, bootstrap, docs, tests)

1. `deploy.yml`: delete `CLOUDFLARED_RELEASE`, the "Install cloudflared" step, the `ProxyCommand` line, and the env entries `CF_ACCESS_CLIENT_ID`, `CF_ACCESS_CLIENT_SECRET`, `DEPLOY_SSH_PRIVATE_KEY`, `DEPLOY_SSH_HOST`, `DEPLOY_SSH_USER`. Add (job `env`, exact shape `NAME: ${{ secrets.NAME }}` / `${{ vars.NAME }}` at 6-space indent, which `DeploymentConfigParityTests.WorkflowKey` matches), per GitHub Environment so staging and production have **separate** hosts and keys:
   - Secrets: `DEPLOY_HOST`, `DEPLOY_PORT` (optional, default 22), `DEPLOY_USER`, `DEPLOY_SSH_KEY` (private key, ed25519).
   - Variables: `DEPLOY_PATH` (unchanged), `DEPLOY_SSH_KNOWN_HOSTS` (see Task 2). `CLOUDFLARE_TUNNEL_TOKEN` stays as is.
2. "Validate inputs and required configuration": required names become `DEPLOY_HOST DEPLOY_USER DEPLOY_SSH_KEY DEPLOY_PATH DEPLOY_SSH_KNOWN_HOSTS` plus the existing app keys (minus `CF_ACCESS_*`, `DEPLOY_SSH_*` old names, and — Task 4 — `GHCR_PULL_TOKEN`). Add strict format checks, each emitting `::error::<NAME> has an invalid format` without printing the value: `DEPLOY_HOST` `^[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?$`; `DEPLOY_PORT` empty or `^[0-9]{1,5}$` and 1..65535; `DEPLOY_USER` `^[a-z_][a-z0-9_-]{0,31}$`; `DEPLOY_PATH` `^/[A-Za-z0-9._/-]{1,200}$` with no `..`; `DEPLOY_SSH_KEY` must start with `-----BEGIN OPENSSH PRIVATE KEY-----`. Reject `VERSION=latest` (`::error::version must be one exact released tag, not 'latest'`).
3. "Configure SSH" (renamed from "…over Cloudflare Access"): write the key (`umask 077`, `printf '%s\n'`), then the config with a **quoted** heredoc plus values already validated: `Host nx-deploy`, `HostName`, `Port ${DEPLOY_PORT:-22}`, `User`, `IdentityFile ~/.ssh/deploy_key`, `IdentitiesOnly yes`, `BatchMode yes`, `StrictHostKeyChecking yes`, `UserKnownHostsFile ~/.ssh/known_hosts`, `GlobalKnownHostsFile /dev/null`, `UpdateHostKeys no`, `HostKeyAlgorithms ssh-ed25519`, `PasswordAuthentication no`, `ConnectTimeout 20`, `ServerAliveInterval 15`, `ServerAliveCountMax 4`. No `ProxyCommand`. Plain `ssh`/`scp` are used by all later steps (not `appleboy/*`: no third-party action sees the key, nothing to SHA-pin, host key is verified every run). All later steps already use the `nx-deploy` alias; do not change their remote commands except where listed below.
4. "Remove SSH material" (`if: always()`): `rm -rf ~/.ssh/deploy_key ~/.ssh/config ~/.ssh/known_hosts`.
5. `scripts/gh-bootstrap-environments.sh` CATALOG: remove `CF_ACCESS_CLIENT_ID`, `CF_ACCESS_CLIENT_SECRET`, `DEPLOY_SSH_PRIVATE_KEY`, `DEPLOY_SSH_HOST`, `DEPLOY_SSH_USER`; add `secret|DEPLOY_HOST|required`, `secret|DEPLOY_PORT|optional`, `secret|DEPLOY_USER|required`, `secret|DEPLOY_SSH_KEY|required`, `variable|DEPLOY_SSH_KNOWN_HOSTS|required` (`DEPLOY_PATH` stays). `--list` must print the new names and none of the removed ones.
6. `docs/deploy/secrets-and-variables.md` (Vietnamese): in BOTH the `staging` and `production` tables remove the five retired rows and add the five new rows with how-to-obtain (`ssh-keygen -t ed25519 -f nx-deploy-<env> -C nx-deploy-<env>`, **a different key per environment**; `DEPLOY_PORT` default 22; known hosts → `host-hardening.md`). Also fix the intro/`Required now` wording where it mentions Cloudflare Access.
7. `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`: change **only** `s_deployOnlyKeys` to exactly `"DEPLOY_SSH_KEY", "DEPLOY_HOST", "DEPLOY_PORT", "DEPLOY_USER", "DEPLOY_PATH", "DEPLOY_SSH_KNOWN_HOSTS", "GHCR_PULL_TOKEN"` (the last stays because Task 4 keeps it as an optional fallback in the env block). No assertion changes; all 7 existing tests must still pass. Other tests that pin these keys: none besides this file (verified by `git grep` of `CF_ACCESS|DEPLOY_SSH_|cloudflared access` — only the files above); re-run that grep after your edits and expect only `docs/execution/*` history.
8. `docs/deploy/cloudflare-tunnel.md`: drop all SSH-only parts listed in Findings (row 16, host-connector sentence of line 18, §3, §4, §5, the `ProxyCommand` test line). Rewrite line 3 as: no web ports are opened (`ws.`/`files.` go through the tunnel); the only inbound port is SSH for deploys, see `host-hardening.md`. Renumber the remaining sections and fix the "xem mục 7" cross-reference. Keep §1, §2 rows 13-15, IP thật của client, and the Webhook section byte-for-byte except renumbering. `docs/deploy/README.md` step 3: "SSH trực tiếp (key-only, host key đã ghim)".

### Task 2 — Pinned host key, fail closed

1. `DEPLOY_SSH_KNOWN_HOSTS` is a **Variable** (public key, not secret) holding exactly one line `ssh-ed25519 <base64>` (no host column). Validate `^ssh-ed25519 [A-Za-z0-9+/]{20,}={0,2}$`.
2. In "Configure SSH" write `known_hosts` as: host column = `DEPLOY_HOST` when port is 22, else `[DEPLOY_HOST]:DEPLOY_PORT` (OpenSSH's non-default-port format), then a space and the variable. `chmod 0600`. A missing/invalid variable aborts the run before any network traffic. Never fall back to `ssh-keyscan` or `accept-new` in the workflow (that is trust-on-every-run).
3. `docs/deploy/host-hardening.md` section "Lấy dòng known_hosts": from a trusted machine `ssh-keyscan -t ed25519 -p <port> <host>` (keep only the key part); verify out-of-band on the server console with `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` against `ssh-keygen -lf <(echo 'ssh-ed25519 <base64>')` (SHA256 fingerprints must match); then `gh variable set DEPLOY_SSH_KNOWN_HOSTS --env <env> --repo ppn-systems/nx --body 'ssh-ed25519 …'`. Rotation: repeat after host reinstall; an unexplained `Host key verification failed` is a possible MITM — investigate first. Mention the host-key mismatch is expected to fail the deploy (that is the feature).

### Task 3 — Idempotent host provisioning (new `deploy/provision-host.sh`)

1. New bash script, `set -euo pipefail`, run **from stdin** so it needs no pre-existing directory: workflow step "Provision host (idempotent)" = `ssh nx-deploy "bash -s -- '${DEPLOY_PATH}'" < deploy/provision-host.sh` placed after "Configure SSH" and before "Upload stack files". Argument 1 = deploy path (`${1:?…}`). Each check is "is it there and right?"; nothing is reinstalled or restarted if already correct:
   - Docker + compose plugin: `docker --version` and `docker compose version` present → print versions. Missing → if `sudo -n true` succeeds, install with `curl -fsSL https://get.docker.com | sudo sh` and `sudo usermod -aG docker "$USER"` (membership applies to the next login, so after installing print `Docker installed; re-run the deploy (new group membership)` and exit 1); if sudo is unavailable → exit 1 with `Docker or the compose plugin is missing and passwordless sudo is not available; follow docs/deploy/host-hardening.md section 1`.
   - Deploy path: if it exists and `stat -c %U` is not the current user → error (never chown). If missing and writable parent → `mkdir -p`; else with sudo `mkdir`+`chown "$USER":`.
   - Swap: if `swapon --show` is empty → with `sudo -n`: `fallocate -l "${NX_SWAP_GB:-2}G" /swapfile` (fallback `dd`), `chmod 600`, `mkswap`, `swapon`, and append `/swapfile none swap sw 0 0` to `"${NX_FSTAB:-/etc/fstab}"` only if `grep -qE '^[^#]*[[:space:]]/swapfile[[:space:]]'` does not already match; without sudo print a `warning` and continue (swap is advisory, not a deploy blocker).
2. Quote everything; no word-splitting; never `set -x`/`xtrace`; the script prints no secrets (it receives none).

### Task 4 — Short-lived GHCR credential, logged out on every exit path

1. Permissions: `deploy.yml` top-level → `contents: read` + `packages: read`; `packages.yml` job `deploy-staging` → `contents: read` + `packages: read`. Nothing broader (no `packages: write`).
2. "Upload configuration (never echoed)": the token written to `.ghcr-login` is `${GHCR_PULL_TOKEN:-}` if non-empty, else `GITHUB_TOKEN`. Add `GITHUB_TOKEN: ${{ github.token }}` to that step's own `env:` only (not the job block). `GHCR_PULL_TOKEN` stays in the job env block as an optional fallback and leaves the required-name list. `GHCR_USER` stays `${GITHUB_ACTOR}`. Never echo either; keep `tr -d '\r\n'`.
3. `gh-bootstrap-environments.sh`: `GHCR_PULL_TOKEN` tier `required` → `optional`; `secrets-and-variables.md` both rows `Optional` + explanation of the package "Actions access" check from the Suspected finding.
4. `remote-deploy.sh`: define and install before `.env.fragment`/`.ghcr-login` are read:
   ```bash
   cleanup() {
     local rc=$?
     rm -f .env.fragment .ghcr-login
     docker logout ghcr.io >/dev/null 2>&1 || true
     return "$rc"
   }
   trap cleanup EXIT
   ```
   Remove the two scattered `rm -f` lines; keep `docker login … --password-stdin >/dev/null`. Do not point `DOCKER_CONFIG` at a temp dir (hides user-installed compose plugins).

### Task 5 — Disk guard, bounded prune, previous-tag log, post-success prune

1. New `deploy/deploy-lib.sh` (functions only, sourced by `remote-deploy.sh` with `. ./deploy-lib.sh` right after `cd "$deploy_path"`; no `set` options; PPN two-line header comment like sibling scripts):
   - `prune_unused_images`: `docker image prune -f >/dev/null || true`, then `docker image prune -af --filter "until=${NX_PRUNE_UNTIL_HOURS:-168}h" >/dev/null || true`. Never `-a` without the `until=` filter, never `docker system prune`, never `--volumes`. Docker never removes an image referenced by any container, so the running (= rollback) stack's images survive as long as the prune runs **before** `up`.
   - `check_free_space <docker_root> <min_kb>`: `df -Pk -- "$root" | awk 'NR==2 {print $4}'`; non-integer or `< min_kb` → stderr `Only <N> MiB free on the Docker root volume after pruning — below the <M> MiB safety margin. Refusing to pull: this is disk pressure, not a registry or network problem. Free space by hand (docker image ls; docker builder prune) and re-run.` and return 1.
2. `remote-deploy.sh`: add `pre_deploy_checks`, called once **before** the line `if deploy_stack && gate`: print `Previous healthy tag: <NX_IMAGE_TAG of .env.previous or none>; deploying <version>`; `prune_unused_images`; `check_free_space "$(docker info -f '{{.DockerRootDir}}')" "${NX_DEPLOY_MIN_FREE_KB:-2097152}"` (2 GiB); then call the empty named hook `pre_deploy_backup_hook` (defined directly above as `pre_deploy_backup_hook() { :; }` with the comment `# Hook for prompt 143 (pre-deploy database backup). Intentionally empty here.`). A failure exits 1 before any pull/up/promotion, so no rollback runs for a disk error. After the **successful** gate (inside the existing success branch, after `cp .env .env.previous`) call `prune_unused_images` once more so the superseded tag does not linger (atmosos does the same).
3. Do not write the text `compose pull` in any comment/string above the `resolve_profiles` call line; do not write `set -x`, `xtrace`, `bash -x` anywhere in the script or in `deploy.yml`; keep `set -euo pipefail` as the 5th line.

### Task 6 — Gate/rollback logic testable in CI without Docker

1. Move **behaviour-preservingly** into `deploy-lib.sh`: `healthy`, `gate` (loop bound `${NX_GATE_ATTEMPTS:-24}`, interval `${NX_GATE_INTERVAL:-5}`; defaults identical to today) and a new `rollback_target <env_file> <version>` that prints the `NX_IMAGE_TAG` of `<env_file>` (same `grep | tail -n1 | cut -d= -f2- | tr -d "'" || true` parsing) and returns 0 only when non-empty and different from `<version>`. `compose()`, `resolve_profiles`, `stop_deselected_connectors`, `deploy_stack` and the whole `if deploy_stack && gate … Rolling back to … cp .env.previous .env … resolve_profiles … deploy_stack && gate` block stay in `remote-deploy.sh`, textually unchanged except `previous="$(rollback_target .env.previous "$version")"`, preserving the `if [ -n "$previous" ] && [ "$previous" != "$version" ]` shape.
2. New `deploy/remote-deploy.test.sh` (bash, `set -uo pipefail`, < 15 s, no Docker, no network). It builds a temp dir, puts stub executables **first on `PATH`** (`docker`, `sleep` = `exit 0`, `df` printing a POSIX `df -Pk` table with `STUB_AVAIL_KB`, `sudo` that logs its args and drains stdin, `swapon`, `curl` unused), copies the real `remote-deploy.sh`, `deploy-lib.sh`, `provision-host.sh` and a placeholder compose file, writes `.env`, `.env.previous`, `.env.fragment`, `.ghcr-login`, and runs the **real** scripts against scripted stubs. The `docker` stub reads `STUB_SCENARIO`, logs argv only (never stdin) to `$WORK/docker.log`. One `case_*` function each, printing `ok`/`FAIL <name>`; exit 1 if any fails. Required cases (assert exit code, log contents, leftover files):
   - `healthy_all_running`: exit 0; `.env.previous` equals `.env`; `.env.fragment` and `.ghcr-login` gone; `docker logout ghcr.io` logged exactly once, after the last `compose` call; a post-success `image prune` logged.
   - `restart_count_nonzero`, `state_exited`, `health_unhealthy`, `healthz_curl_fails` (`NX_GATE_ATTEMPTS=2`): exit 1; `Rolling back to <old tag>` on stderr; second `up -d` after `.env` restored; logout once.
   - `init_service_exited_is_ignored` (`migrate-init` exited does not fail the gate).
   - `no_previous_tag`, `previous_equals_version`: exit 1, `No previous tag to roll back to.`, no second `up -d`.
   - `rollback_also_unhealthy`: exit 1, message `Rollback to <tag> is also unhealthy.`.
   - `profiles_recomputed_on_rollback`: new `.env` has `NX_OMNICHANNEL_CONNECTORS='zalo'`, `.env.previous` has it empty; rollback `up -d` line has no `--profile connector-zalo` (guards 139).
   - `low_disk_refuses_before_pull`: `STUB_AVAIL_KB=1048576` → exit 1, stderr has `safety margin`, no `pull`/`up` in `docker.log`, no `Rolling back`, logout logged, `.ghcr-login` gone; `3145728` → proceeds.
   - `prune_is_bounded`: log has `image prune -f` and `image prune -af --filter until=168h`; never `image prune -a` without `--filter`, `system prune` or `--volumes`.
   - `login_failure_leaves_no_files` (stub `docker login` exits 1): non-zero exit, `.ghcr-login`/`.env.fragment` removed.
   - `token_never_in_output`: sentinel `TOKEN-SENTINEL-123` appears in no stdout/stderr and not in `docker.log`.
   - Lib units: `rollback_target` (empty / same / different / quoted), `check_free_space` boundary (`min_kb` passes, `min_kb-1` fails, non-numeric fails).
   - Provision: `provision_all_present_no_sudo_calls` (docker, compose, path, swap present → exit 0, `sudo` never logged); `provision_missing_docker_without_sudo_fails` (exit 1, message names `host-hardening.md`); `provision_creates_swap_once` (no swap, sudo ok, temp `NX_FSTAB` → `mkswap` and `swapon` logged and exactly one `/swapfile` line in the temp fstab after running **twice** with swap then reported active on the second run).
3. `ci.yml`: add **one** step to job `test` before "Build": `name: Deploy script tests`, `if: matrix.shard == 'light'`, `shell: bash`, `timeout-minutes: 2`, `run: bash deploy/remote-deploy.test.sh`. Do not change any `expected:` (`app` 1, `host` 2, `satellites` 3, `light` 6); do not run it in `windows`.
4. New `tests/architecture/Nx.Architecture.Tests/DeployHardeningTests.cs` (header/style/helpers like `DeploymentConfigParityTests`; new `[Fact]`s in an existing project so `Passed!` counts are unchanged): `DeployWorkflow_HasNoCloudflareAccessSsh` (no `cloudflared`, `ProxyCommand`, `CF_ACCESS` in `deploy.yml`, `gh-bootstrap-environments.sh`, `secrets-and-variables.md`), `DeployWorkflow_PinsHostKey_NeverAcceptsNew` (`StrictHostKeyChecking yes`, no `accept-new`, `DEPLOY_SSH_KNOWN_HOSTS` in the required loop), `DeployWorkflow_UsesPerEnvironmentSshSecrets` (`DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_SSH_KEY` from `secrets.`; `DEPLOY_SSH_KNOWN_HOSTS` from `vars.`), `DeployWorkflow_GrantsOnlyPackagesRead` (also in the `deploy-staging` block of `packages.yml`; no `packages: write` in `deploy.yml`), `DeployWorkflow_RejectsLatestTag`, `RemoteDeploy_TrapLogsOutAndRemovesCredentialFiles` (`trap cleanup EXIT` before the first read of `.ghcr-login`; `docker logout ghcr.io`; both rm targets inside `cleanup`), `RemoteDeploy_ChecksDiskBeforeFirstDeployStack` (`pre_deploy_checks` call index < `if deploy_stack`), `DeployLib_PruneIsAlwaysAgeBounded`, `CiRunsDeployScriptTests_InLightShardOnly`, `HostHardeningDoc_CoversKeyOnlyAuthFirewallAndKnownHosts` (doc contains `PasswordAuthentication no`, `ssh-keyscan`, `ssh-keygen -lf`, `fail2ban`, `docker`).
5. Do not edit existing assertions of `MessengerDeploymentWiringTests.cs`; the extraction keeps every literal it pins. Only if a pinned literal truly disappears, adapt that single assertion without loosening it (same strings and ordering) and say so in the PR body.

### Task 7 — Host-hardening doc (`docs/deploy/host-hardening.md`, Vietnamese, new)

Sections, concrete commands, each marked "chạy trên console của host, giữ một phiên SSH thứ hai mở khi đổi sshd":
1. Bootstrap (moved from Cloudflare doc §5): install Docker, `useradd -m -s /bin/bash -G docker deploy`, `/opt/nx` owned by `deploy`, `~deploy/.ssh/authorized_keys` mode 600 with the per-environment public key. Warn that membership of the `docker` group is root-equivalent, which is why the deploy key is dedicated, per-environment and key-only.
2. sshd (drop-in `/etc/ssh/sshd_config.d/10-nx-deploy.conf`): `PasswordAuthentication no`, `KbdInteractiveAuthentication no`, `PermitRootLogin no`, `PubkeyAuthentication yes`, `AuthenticationMethods publickey`, `AllowUsers deploy`, `MaxAuthTries 3`, `LoginGraceTime 20`; `sshd -t` before `systemctl reload ssh`.
3. Firewall (ufw): default deny incoming; allow the SSH port from **a source range the owner chooses**. State plainly that GitHub-hosted runner IPs are a very broad, changing set (`https://api.github.com/meta` → `actions`), so a tight allow-list is usually impractical; options: (a) open the SSH port to the world and rely on key-only auth + fail2ban + non-default port (set `Port` in the sshd drop-in, `DEPLOY_PORT` secret and the `known_hosts` port form), (b) allow only the published Actions ranges and refresh them, (c) a self-hosted runner with a fixed IP. No 80/443 needed (tunnel).
4. fail2ban: `apt-get install fail2ban`, `/etc/fail2ban/jail.d/sshd.local` with `[sshd]` `enabled = true`, `port = <ssh port>`, `maxretry = 3`, `bantime = 1h`.
5. Obtain `known_hosts` line (Task 2.3), key rotation, and the ownership of what the provision step may do (it only installs Docker/swap when passwordless sudo exists; the recommended hardened deploy user has **no sudo**, so run `provision-host.sh` steps by hand once).

## Constraints

- Skills: `identity-and-deployment`, `review-gates`, `do-not-do`, `testing`. No product C#; the new test file follows `csharp-aot` style (two-line PPN Apache header, explicit types, no `var`, no `Nx` type prefix, `Read(...)`/`RepositoryLayout.Root` helpers).
- **Never print or log a secret.** No `set -x`/`xtrace`; the workflow must not `echo` host, user, port, key, token, or the `known_hosts` variable. Secrets vs variables stay cleanly separated: `DEPLOY_HOST`/`DEPLOY_PORT`/`DEPLOY_USER`/`DEPLOY_SSH_KEY`/`GHCR_PULL_TOKEN` are Secrets; `DEPLOY_PATH`/`DEPLOY_SSH_KNOWN_HOSTS` are Variables; `GITHUB_TOKEN` is neither. Update `secrets-and-variables.md` and `gh-bootstrap-environments.sh` in the same PR. `DeploymentConfigParityTests` (only `s_deployOnlyKeys` may change) and `MessengerDeploymentWiringTests` must stay exact. Never weaken a test.
- Plausible wrong fixes: (a) host key as a Secret/committed, or `ssh-keyscan` at run time (re-creates trust-on-every-run); (b) `StrictHostKeyChecking yes` but an empty `known_hosts` tolerated (must fail closed); (c) keeping the same SSH key for both environments; (d) `docker logout` only on the happy path (the trap must cover login failure, gate failure, rollback, `set -e` aborts); (e) pruning with unfiltered `-af` or `system prune`; (f) raising `expected:` or faking a `Passed!` line for the shell test; (g) moving `resolve_profiles`/`deploy_stack`/the rollback block into the lib (breaks the pinned literals and 139); (h) removing the `cloudflared` compose service or `CLOUDFLARE_TUNNEL_TOKEN` — only SSH goes; (i) unquoted heredoc/values in the ssh config (option injection).
- No word-splitting: quote all expansions; arrays only with the `${arr[@]+"${arr[@]}"}` idiom; no `for x in $(…)`.
- No change to `deploy/docker-compose.yml`, `deploy/.env.example`, any `.csproj` or product code.
- Out of scope: backups (143), per-IP throttling keys (141), Messenger page-connect backend (140), resume-storm tests (136), cosign/image signing, replacing `get.docker.com` with apt-repo pinning (note as follow-up).
- Stay strictly inside `Declared paths`; any other edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `grep -riE "cloudflared|ProxyCommand|CF_ACCESS|DEPLOY_SSH_(HOST|USER|PRIVATE_KEY)" .github/workflows/deploy.yml scripts/gh-bootstrap-environments.sh docs/deploy tests/architecture` prints only the Cloudflare **Tunnel** doc/compose-related mentions of `cloudflared` (the container) and the `DeployHardeningTests` negative assertions; `deploy.yml` has no `cloudflared` string.
- [ ] `deploy.yml` env block has `DEPLOY_HOST`, `DEPLOY_PORT`, `DEPLOY_USER`, `DEPLOY_SSH_KEY` (`secrets.`) and `DEPLOY_PATH`, `DEPLOY_SSH_KNOWN_HOSTS` (`vars.`); each required one missing fails with `::error::Missing required secret/variable <NAME>` before any SSH connection; malformed host/port/user/path/key/known_hosts fails with `::error::<NAME> has an invalid format` without printing the value.
- [ ] ssh config contains `StrictHostKeyChecking yes`, `Port`, `HostKeyAlgorithms ssh-ed25519`, `BatchMode yes` and no `accept-new`; `known_hosts` entry uses `[host]:port` when port ≠ 22; the cleanup step removes `known_hosts`.
- [ ] `bash deploy/remote-deploy.test.sh` exits 0 without Docker, prints one `ok` for every case named in Task 6.2 (including the three provision cases), in under 15 s; `low_disk_refuses_before_pull` shows exit 1 + `safety margin` + no `pull`/`up` with 1 GiB free.
- [ ] `trap cleanup EXIT` precedes the first read of `.ghcr-login`; `login_failure_leaves_no_files` and `token_never_in_output` pass.
- [ ] `deploy.yml` and `packages.yml` `deploy-staging` grant `packages: read`; `GHCR_PULL_TOKEN` is optional in workflow, doc and catalog; with it unset `.ghcr-login` carries `GITHUB_TOKEN`.
- [ ] `deploy.yml` rejects `version=latest` with `::error::version must be one exact released tag, not 'latest'`.
- [ ] `docs/deploy/host-hardening.md` exists with the five sections of Task 7; `cloudflare-tunnel.md` keeps the webhook section and `files.<domain>`/`/webhooks/facebook` text; `scripts/gh-bootstrap-environments.sh --list` prints `DEPLOY_HOST DEPLOY_PORT DEPLOY_USER DEPLOY_SSH_KEY DEPLOY_SSH_KNOWN_HOSTS` and none of `CF_ACCESS_CLIENT_ID`, `CF_ACCESS_CLIENT_SECRET`, `DEPLOY_SSH_PRIVATE_KEY`, `DEPLOY_SSH_HOST`, `DEPLOY_SSH_USER`.
- [ ] `ci.yml` has the single `Deploy script tests` step (`matrix.shard == 'light'`); every `expected:` unchanged and the `light` log still reports `Passed! lines: 6 (expected 6)`.
- [ ] `DeployHardeningTests` (all 10 methods), `DeploymentConfigParityTests` (all 7) and `MessengerDeploymentWiringTests` (all, incl. `ConnectorSelection_IsParsedBeforeFirstComposePull`, `Rollback_RecomputesProfilesFromRestoredEnv`, `DeployScript_KeepsStrictModeAndAvoidsWordSplitting`, `DeployScripts_NeverTraceOrEchoConfiguration`, `CloudflareDoc_DocumentsWebhookRouteWithoutAccess`) pass.
- [ ] `bash -n` passes on the four scripts; `shellcheck` (if installed) reports no new warnings.
- [ ] Post-merge manual checks listed as **pending** in the PR body (the executor cannot do them): first staging deploy with `GHCR_PULL_TOKEN` unset pulls with `GITHUB_TOKEN` (or GHCR `denied` → grant package Actions access or keep the PAT); staging and production have distinct `DEPLOY_SSH_KEY`; the host key fingerprint was verified on the console before setting `DEPLOY_SSH_KNOWN_HOSTS`.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never in parallel; target .csproj directly.
bash -n deploy/remote-deploy.sh
bash -n deploy/deploy-lib.sh
bash -n deploy/provision-host.sh
bash -n deploy/remote-deploy.test.sh
bash deploy/remote-deploy.test.sh
bash scripts/gh-bootstrap-environments.sh --list
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Database backups, restore tests, any backup service/volume in compose (prompt 143); only the empty `pre_deploy_backup_hook`.
- Per-IP throttling and its env keys (141), Facebook Page connect backend (140), resume-storm tests (136).
- Changing `deploy/docker-compose.yml`, `deploy/.env.example`, image tags, or the Cloudflare Tunnel for app traffic.
- Image signing/verification, pinning the Docker install to an apt repository, a bastion/jump host.
