# 355 — Missing optional secrets switch off only their own feature

> **Type:** feat (deploy)
> **Scope:** `shared: deployment configuration`, plus one Host startup warning
> **Depends on:** 354, 359
> **Declared paths:**
> - `.github/workflows/deploy.yml`
> - `deploy/resolve-features.sh`
> - `deploy/resolve-features.test.sh`
> - `.github/workflows/ci.yml`
> - `deploy/remote-deploy.sh`
> - `deploy/remote-deploy.test.sh`
> - `deploy/docker-compose.yml`
> - `deploy/.env.example`
> - `scripts/gh-bootstrap-environments.sh`
> - `docs/deploy/README.md`
> - `docs/deploy/cloudflare-tunnel.md`
> - `docs/deploy/push-providers.md`
> - `docs/deploy/secrets-and-variables.md`
> - `server/Nx.Host/Composition/IdentityComposition.cs`
> - `server/Nx.Host/Composition/PostgresHost.cs`
> - `server/Nx.Host/Internal/Logging.cs`
> - `tests/server/Nx.Host.Tests/BootstrapConfigurationWarningTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/DeployHardeningTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/MessengerDeploymentWiringTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OptionalFeatureDeploymentTests.cs`

## Context

Owner decision: a secret may be left out. The feature that needs it is then off, and everything else must still deploy and run. Today the deploy workflow fails on a missing storage key, tunnel token or connector key, although the programs already tolerate most of them. In the other direction, push never runs even when it is configured, because nothing activates its compose profile.

## Findings

- Verified: `.github/workflows/deploy.yml`, step "Validate inputs and required configuration", requires the tunnel token and six file-storage keys next to the core keys. Step "Validate omnichannel configuration" fails when a selected connector has no key or when only one webhook key is set.
- Verified: step "Upload configuration (never echoed)" writes one line per key of `deploy/.env.example`, so an unset key arrives on the host as an empty value.
- Verified: service `fcm` has `profiles: ["push"]` in `deploy/docker-compose.yml`, but `resolve_profiles` in `deploy/remote-deploy.sh` never adds that profile.
- Verified: `cloudflared` has no profile, and no service publishes a host port. Without the tunnel the server is reachable only inside the compose network.
- Verified: the programs degrade by themselves. `StorageComposition.Create` returns no storage service without a ticket secret; the sidecar maps presign and webhook routes only when configured and always serves `/healthz`; both connectors keep attachments as placeholders without `NX_S3_BUCKET`; `Nx.FCM` disables each provider that lacks configuration.
- Verified: `healthy` in `deploy/deploy-lib.sh` checks the services of the active profiles only.
- Verified: `IdentityComposition.BootstrapAsync` does nothing and logs nothing when slug, owner e-mail or owner password is empty. On a fresh database nobody can then sign in, with no hint why.
- Verified: `DeployHardeningTests` asserts the text `DEPLOY_SSH_KNOWN_HOSTS CLOUDFLARE_TUNNEL_TOKEN` in the workflow.
- Suspected: a client that asks for an upload ticket while the Host has no `StorageHandlers` (`HandlerRegistration.MapStorage`) may wait for a timeout instead of getting a rejection. Check it with a Host test or by reading the dispatcher. Report the result in the PR; if it hangs, open a follow-up issue labelled `blocked` titled `[exec 355] upload without storage` and finish the rest.

## Tasks

1. `deploy/resolve-features.sh` (POSIX `sh`, reads environment variables only). It prints one `NAME=VALUE` override per line on stdout, and `::warning::` lines on stderr that name the feature and the missing variable names. It always exits `0`. Override values are only empty strings or the filtered connector list, never a secret.

   | Feature | Needs | When incomplete |
   |:--|:--|:--|
   | Files | `NX_STORAGE_TICKET_SECRET`, `NX_SIDECAR_PUBLIC_URL`, `NX_S3_ENDPOINT`, `NX_S3_BUCKET`, `NX_S3_ACCESS_KEY`, `NX_S3_SECRET_KEY` | blank all six and `NX_SELF_HOST_STORAGE` |
   | Zalo | `NX_OMNI_SECRET_KEY`, only if `zalo` is selected | drop `zalo` from `NX_OMNICHANNEL_CONNECTORS` |
   | Messenger | `NX_PAGE_TOKEN_KEY`, only if `messenger` is selected | drop `messenger` |
   | Messenger webhook | `FACEBOOK_APP_SECRET`, `FACEBOOK_VERIFY_TOKEN` | blank both and `FACEBOOK_APP_SECRET_PREVIOUS` |
   | FCM | `FCM_PROJECT_ID`, `FCM_SERVICE_ACCOUNT_JSON_B64` | blank both |
   | APNs | `APNS_AUTH_KEY_P8_B64`, `APNS_KEY_ID`, `APNS_TEAM_ID`, `APNS_BUNDLE_ID` | blank all four |
   | WNS | `WNS_CLIENT_ID`, `WNS_CLIENT_SECRET` | blank both |
   | Tunnel | `CLOUDFLARE_TUNNEL_TOKEN` | nothing to blank; warn that the server is not reachable from outside |

   A provider with no key set at all needs no per-provider warning; one line "push is off" is enough when none is complete.
2. `deploy.yml`:
   - keep as required: the five `DEPLOY_*` keys, `POSTGRES_PASSWORD`, `NX_DB_RUNTIME_PASSWORD`;
   - remove the "missing" errors from the omnichannel step, and keep every "invalid" error (unknown connector name, malformed `NX_PAGE_TOKEN_KEY`, equal keys);
   - in "Upload configuration", apply the overrides of the script while writing the fragment.
3. `docker-compose.yml`: `cloudflared` gets `profiles: ["tunnel"]`. The optional variables of `host` and `sidecar` become `${NAME:-}`. The core ones keep `${NAME?}`.
4. `remote-deploy.sh`: `resolve_profiles` adds `--profile tunnel` when the token is set, and `--profile push` when at least one provider is complete. As for `db-backup`, stop and remove `cloudflared` and `fcm` containers when their profile is off. A rollback recomputes both.
5. `ci.yml`: run `bash deploy/resolve-features.test.sh` next to the existing deploy script test.
6. `gh-bootstrap-environments.sh`: the keys of the table become `optional`, as do the four FCM/APNs/WNS groups if they are marked `reserved`.
7. Host: `BootstrapAsync` logs a warning (next free `EventId`) when it is skipped and no organization exists. The message names the missing variables, never a value. Use the existing `ListOrganizationIdsAsync`. No warning when an organization already exists.
8. Documentation in Vietnamese: one table in `secrets-and-variables.md` with feature, needed keys and what happens without them; correct every row that still says required; in `cloudflare-tunnel.md` and `README.md` the `tunnel` profile for manual `docker compose` use; in `push-providers.md` that the profile is now activated automatically. Where `secrets-and-variables.md` describes the retention job, add one sentence: push queue rows are deleted after 7 days (prompt 359).
9. Tests:
   - `resolve-features.test.sh`: everything set gives no output; each feature incomplete; both connectors selected with one key; no secret value ever appears in stdout or stderr.
   - `remote-deploy.test.sh`: push and tunnel profiles on and off, container removal when off, recomputation on rollback.
   - `OptionalFeatureDeploymentTests`: the required list of the workflow is exactly the seven core keys; every key of the table is forwarded; `cloudflared` and `fcm` have their profiles.
   - `BootstrapConfigurationWarningTests`: warning on a fresh database, none when an organization exists.
   - Update the pinned text in `DeployHardeningTests` without weakening its SSH assertions.

## Constraints

- A **missing** value switches a feature off. A **malformed** value still fails the deploy: it is a mistake, not a choice.
- The backup rules of `deploy/backup/check-config.sh` do not change.
- Fail closed: the webhook must never be served without signature verification, and storage never with a default ticket secret in production.
- Plausible wrong fix: only deleting names from the required list. A half-configured storage group would then be advertised to clients, and uploads would fail later.
- Secret values never appear in logs, warnings, arguments or test output.
- `identity-and-deployment`, `review-gates`, `csharp-aot`, `do-not-do` apply. No line-count pins.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] With only the seven core keys, the workflow validation passes and `docker compose config` succeeds with the resulting file.
- [ ] Each row of the table is covered by a passing case in `resolve-features.test.sh`.
- [ ] `remote-deploy.test.sh` shows `--profile push` with one complete provider, and its absence otherwise.
- [ ] `BootstrapConfigurationWarningTests` passes.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
bash deploy/resolve-features.test.sh
bash deploy/remote-deploy.test.sh
bash scripts/gh-bootstrap-environments.sh --list
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Setting any secret, running a deploy, the admin portal workflow, backup rules, and new user interface for disabled features.
