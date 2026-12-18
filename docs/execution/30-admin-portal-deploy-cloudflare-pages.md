# 30 — Deploy the admin portal to Cloudflare Pages (manual, staging and production)

> **Type:** ci
> **Scope:** `shared: CI/CD` admin portal deploy workflow + deploy docs
> **Depends on:** 28
> **Declared paths:**
> - `.github/workflows/deploy-admin.yml`
> - `docs/deploy/admin-portal.md`
> - `docs/deploy/secrets-and-variables.md`
> - `docs/deploy/README.md`
> - `wasm/Nx.Web/wwwroot/_headers`
> - `wasm/Nx.Web/Nx.Web.csproj`
> - `docs/execution/30-admin-portal-deploy-cloudflare-pages.md`

## Context

Prompt 28 built the Blazor WebAssembly admin portal as a static site. It needs a home: Cloudflare Pages, which fits the existing Cloudflare Tunnel setup and serves the `_headers` and `_redirects` files the portal already ships. The owner's rule for packaging is "do not build on every push": deploys run only when someone presses the button, with staging and production as GitHub Environments like `deploy.yml`. The portal's service worker and silent-update logic (prompt 28 Tasks 10b–10c) depend on the deploy stamping a build id, and its connection depends on the deploy writing the server URL and pinned public key.

## Findings

- Verified: `deploy.yml` is `workflow_dispatch` with a `target` choice (`staging`, `production`), `environment: ${{ inputs.target }}`, and a `concurrency` group per target — `.github/workflows/deploy.yml:5-37`.
- Verified: `docs/deploy/secrets-and-variables.md` has one table per scope (Repository, Environment `staging`, Environment `production`), split into Secrets and Variables, columns `Name | Secret or Variable | Required now / Reserved (feature) | Used by (workflow/service) | How to obtain/generate | Example format`, written in Vietnamese.
- Verified (prompt 28): the portal reads `wwwroot/appsettings.json` → `Server.WebSocketUrl`, `Server.PublicKeyHex`, `Server.OrganizationSlug`; the publish takes MSBuild property `AdminBuildId` and writes it to `version.json` and the `nx-build` meta tag; `_headers` and `_redirects` are in `wwwroot/`. Read the merged files before writing the workflow; if a name differs, the merged code wins.
- Verified: actions in this repository are pinned by version tag in the existing workflows; follow the same pinning style found in `deploy.yml` and `packages.yml`.
- Suspected: Cloudflare Pages serves `/index.html` with a redirect to `/` and applies `_headers` rules by path prefix. Check the deployed staging site with `curl -sI` as described in Definition of done.

## Tasks

1. Create `.github/workflows/deploy-admin.yml`:
   - `on: workflow_dispatch` with inputs `target` (choice: `staging`, `production`; default `staging`) and `ref` (string, default empty = the branch the run was started from). No `push`, `pull_request` or `schedule` trigger.
   - `permissions: contents: read`; `concurrency: group: deploy-admin-${{ inputs.target }}`, `cancel-in-progress: false`; `environment: ${{ inputs.target }}`; `timeout-minutes: 20`.
   - Guard step: a `production` run whose resolved ref is not the default branch fails with a clear message.
   - Steps: checkout the ref; set up the .NET SDK the same way `ci.yml` does (including the package-feed auth it uses); compute `BUILD_ID` = first 12 characters of the commit SHA; `dotnet publish wasm/Nx.Web/Nx.Web.csproj -c Release -o out -p:AdminBuildId=$BUILD_ID`.
   - Write the runtime configuration into `out/wwwroot/appsettings.json` with `jq` from the environment's variables: `Server.WebSocketUrl = vars.ADMIN_WEBSOCKET_URL`, `Server.PublicKeyHex = vars.ADMIN_SERVER_PUBLIC_KEY`, `Server.OrganizationSlug = vars.ADMIN_ORGANIZATION_SLUG` (may be empty).
   - Validation step, failing the run before any upload: `ADMIN_WEBSOCKET_URL` starts with `wss://`; `ADMIN_SERVER_PUBLIC_KEY` matches `^[0-9a-fA-F]{64}$`; `out/wwwroot/version.json` contains `BUILD_ID`; `out/wwwroot/index.html` contains `BUILD_ID` and no `<script>` tag with inline content; `_headers`, `_redirects`, `service-worker.js` and `service-worker-assets.js` exist; no file named `appsettings.Development.json` is in the output.
   - Deploy with `cloudflare/wrangler-action` running `pages deploy out/wwwroot --project-name=${{ vars.ADMIN_PAGES_PROJECT }} --branch=${{ inputs.target == 'production' && 'main' || 'staging' }} --commit-hash=<sha>`, using secrets `CLOUDFLARE_API_TOKEN` and `CLOUDFLARE_ACCOUNT_ID`.
   - Final step writes a job summary: target, ref, build id, the deployment URL returned by wrangler.
   - No secret is echoed; the public key and URL are not secrets and may appear in the summary.
2. If `_headers` from prompt 28 does not yet mark `/appsettings.json` and `/version.json` as `Cache-Control: no-cache`, add those rules. If `Nx.Web.csproj` does not copy `_headers`/`_redirects` to the publish output, fix the item metadata. Change nothing else in either file.
3. Write `docs/deploy/admin-portal.md` in Vietnamese, in the style of the other files in `docs/deploy/`:
   - what the portal is and that it is a static site with no server-side code;
   - one-time setup: create a Cloudflare Pages project (Direct Upload, no Git integration), attach a custom domain per environment, create an API token with only "Cloudflare Pages: Edit" on the account;
   - how to get the server public key (the 64-hex X25519 key `Nx.Host` logs at start, the same one the desktop app shows on first connect) and why it must be set per environment;
   - how to run the workflow, how to roll back (re-run with an older `ref`, or promote an older deployment in the Pages dashboard);
   - how updates reach users (silent reload driven by `version.json`; nothing is re-downloaded when the build id is unchanged);
   - a short troubleshooting list: blank page after deploy (stale service worker → the update check resets it), "Cấu hình máy chủ không hợp lệ" (missing or wrong public key), cannot connect (the WebSocket hostname must route through the tunnel to `Nx.Host`).
4. Update `docs/deploy/secrets-and-variables.md`: add rows to both environment sections, same columns and language — Secrets `CLOUDFLARE_API_TOKEN`, `CLOUDFLARE_ACCOUNT_ID`; Variables `ADMIN_PAGES_PROJECT`, `ADMIN_WEBSOCKET_URL`, `ADMIN_SERVER_PUBLIC_KEY`, `ADMIN_ORGANIZATION_SLUG` (optional). "Used by" is `deploy-admin.yml`. Link the new page from `docs/deploy/README.md`.

**WebSocket origin allow-list (finding from prompt 28).** Nalix `NetworkWebSocketOptions.AllowedOrigins` is empty on `Nx.Host`, and a browser sends an `Origin` header on the WebSocket upgrade. Read how `server/Nx.Host` builds or binds `NetworkWebSocketOptions` (and how the prompt 28 smoke script got a browser connection accepted locally), then in `docs/deploy/admin-portal.md` add a section "Cho phép origin của cổng quản trị" that names the exact setting (environment variable or configuration key) the operator must set on `Nx.Host` to the portal's origin for staging and production, with an example value, and add that setting to `docs/deploy/secrets-and-variables.md` as a variable (not a secret). Never recommend a wildcard origin. If `Nx.Host` has no way to set the allow-list from configuration, do not edit `server/`: open a `blocked` issue `[exec 30] Nx.Host cannot configure allowed WebSocket origins` with the file and line evidence, and finish the rest of the prompt.

## Constraints

- Manual dispatch only; never build or deploy the portal on push (owner's packaging rule).
- Secrets versus variables: only the Cloudflare API token and account id are secrets. The WebSocket URL, public key and organization slug are variables, because they are public values shipped to every browser.
- Never commit a real token, account id, hostname or key. Examples in docs use `example.com` and obviously fake values.
- The workflow must not need any secret of `deploy.yml` (no SSH key, no tunnel token).
- Wrong fix: baking the server URL or key into the repository's `appsettings.json`. They differ per environment and are written at deploy time.
- Wrong fix: deploying the `out` folder root instead of `out/wwwroot`, which would publish build metadata and miss `_headers`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `deploy-admin.yml` has exactly one trigger, `workflow_dispatch`; `grep -nE "^\s+(push|pull_request|schedule):" .github/workflows/deploy-admin.yml` prints nothing.
- [ ] The workflow file parses: `python3 -c "import yaml,sys; yaml.safe_load(open('.github/workflows/deploy-admin.yml'))"` exits `0`; if `actionlint` is available it reports no error.
- [ ] Running the publish and the validation step's shell locally with `ADMIN_WEBSOCKET_URL=wss://nx.example.com/ws/` and a 64-hex fake key passes; with `ws://…` or a 63-character key it exits non-zero with a message naming the bad variable. The commands and their output are in the PR body.
- [ ] `docs/deploy/secrets-and-variables.md` lists the two secrets and four variables in both `staging` and `production`, and `docs/deploy/admin-portal.md` exists and is linked from `docs/deploy/README.md`.
- [ ] `git grep -nE "wss://[a-z0-9.-]+" -- .github/workflows/deploy-admin.yml docs/deploy/admin-portal.md` shows only `example.com` hosts.
- [ ] The PR body states plainly that the workflow was not run against Cloudflare (no credentials in the executor) and lists the post-merge check for the owner: after the first staging deploy, `curl -sI https://<staging-host>/appsettings.json` and `/version.json` show `cache-control: no-cache`, and `/` shows the `content-security-policy` header.

## Verification

```pwsh
dotnet publish wasm/Nx.Web/Nx.Web.csproj -c Release -o out -p:AdminBuildId=localcheck0001
python3 -c "import yaml; yaml.safe_load(open('.github/workflows/deploy-admin.yml'))"
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any change to `deploy.yml`, `packages.yml` or `ci.yml`.
- Creating the Cloudflare project, DNS records or tokens (the owner does this from the doc).
- Portal features.
