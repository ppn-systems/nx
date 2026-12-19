# 88 — Make AGENTS.md and the agent skills match the repository layout on master

> **Type:** docs
> **Scope:** `shared: agent documentation (AGENTS.md, .agents/skills)`
> **Depends on:** none
> **Declared paths:**
> - `AGENTS.md`
> - `.agents/skills/**/*.md`
> - `docs/execution/88-agents-and-skills-match-repository-layout.md`

## Context

`AGENTS.md` and `.agents/skills/**` are loaded by every executor and reviewer, so a false path or dependency sends them to the wrong project. An earlier prompt (`56`, commit `4203c61`) already fixed the large drift (`app/Nx.Socket` → `client/Nx.Socket`, the `wasm/` portal, `satellites/Nx.FCM`, `deploy/docker-compose*.yml`, per-folder `.slnx` list, tests list). This prompt covers what is still false on `origin/master` after that, found by checking every layout, dependency, service and test statement against the code. It is documentation only: it changes no locked decision in `AGENTS.md`, it only makes descriptions true. Anything that could be a real decision conflict is listed under `Owner questions` and must **not** be edited.

Code was read from `origin/master` at `8169d5c5972515bbb0e82525f269ff2c06c592e3f9f5028d652f242d6af32749` (`git fetch origin master` first; the coordinator working tree lags master, so read files with `git show origin/master:<path>` or check out a fresh branch from `origin/master` before editing; re-read the doc lines below on that branch because line numbers refer to `origin/master`).

## Findings

Verified already true on master (do **not** edit):

- Verified: socket client is `client/Nx.Socket` + `client/Nx.Client.Sessions`; no `app/Nx.Socket` exists — `Nx.sln` project paths, `app/Nx.Desktop.slnx` (`../client/Nx.Socket/Nx.Socket.csproj`, `../client/Nx.Client.Sessions/...`), `client/Nx.Socket/Nx.Socket.csproj:9` (`Nalix.SDK`).
- Verified: `wasm/Nx.Web`, `wasm/Nx.Web.ViewModels`, `tests/wasm/Nx.Web.Tests`, `wasm/Nx.Web.slnx` exist; `AGENTS.md:21` ("the chat client has no Browser WASM head") and `AGENTS.md:22` (portal = administration only) already say exactly this.
- Verified: `satellites/Nx.FCM` exists (`satellites/Nx.FCM/Nx.FCM.csproj:5` `PublishAot`), is in `satellites/Nx.Satellites.slnx`, `tests/Nx.Tests.slnx`, `Nx.sln`; `AGENTS.md:15,34` cover it.
- Verified: compose files live only at `deploy/docker-compose.yml` and `deploy/docker-compose.dev.yml` (`git ls-tree -r --name-only origin/master | grep compose`); none at root.
- Verified: all eight per-folder `.slnx` named in `AGENTS.md:30` exist (`contracts/Nx.Contracts.slnx`, `server/Nx.Host.slnx`, `satellites/Nx.Satellites.slnx`, `ui/Nx.UI.slnx`, `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, `wasm/Nx.Web.slnx`, `tests/Nx.Tests.slnx`); `Nx.sln` has no `tests/` project. "No root `.slnx`" in `avalonia-client/SKILL.md:71,75`, `solution-layout-and-mvvm.md:3`, `build-and-packages.md:21` is true.
- Verified: "Sidecar is the only HTTP surface" is true and consistent with the portal. The portal is a static site served by Cloudflare Pages Direct Upload, not by any Nx process: `docs/deploy/admin-portal.md:3`, `.github/workflows/deploy-admin.yml:4,99,145`. `server/` and `wasm/` contain no `MapGet`/`MapPost`/`Kestrel` (`git grep` on master); the only HTTP routes are in `satellites/Nx.Sidecar`: `Program.cs:66` (`/healthz`), `Endpoints/PresignEndpoints.cs:25` (`/storage/presign`), `Endpoints/LocalObjectStorageEndpoints.cs:54` (`/storage/objects/...`, the local-disk file download side of "file upload/download"), plus the webhook endpoints. No edit and no decision conflict.

Stale statements (paths are `origin/master`; line = line in that file):

- Verified S1: `AGENTS.md:21` says the Avalonia heads share `ui/Nx.UI.{Core,Storage,Showcase,ViewModels,Components}`, `app/Nx.Shell`, `client/Nx.Socket`. `Nx.Shell` does not reference `Nx.UI.Showcase` (`app/Nx.Shell/Nx.Shell.csproj:20-25` references `client/Nx.Socket`, `client/Nx.Client.Sessions`, `ui/Nx.UI.{Core,Components,Storage,ViewModels}`); only `app/Nx.Desktop/Nx.Desktop.csproj:19` references `Showcase`, and `app/Nx.Mobile.slnx` omits it. `client/Nx.Client.Sessions` (referenced at `Nx.Shell.csproj:21`) is not named in the sentence.
- Verified S2: `.agents/skills/avalonia-client/reference/solution-layout-and-mvvm.md:35` gives the chain `Nx.Shell → Components → ViewModels → Nx.UI.Core → Nx.Socket → Nx.Contracts.*`. `ui/Nx.UI.Core/Nx.UI.Core.csproj:12-16` references only `Nx.Contracts.*` (no `Nx.Socket`); `Nx.Socket` is referenced directly by `app/Nx.Shell/Nx.Shell.csproj:20` (and by `wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj:8`).
- Verified S3: `.agents/skills/csharp-aot/reference/build-and-packages.md:19` gives `Nx.Contracts.* ← Nx.Socket ← Nx.UI.Core ← ...` — same false edge as S2; it also omits `Nx.Client.Sessions` (`client/Nx.Client.Sessions/Nx.Client.Sessions.csproj:8-9`: refs `Nx.Contracts.Common`, `Nx.Contracts.Identity` only) and `Nx.UI.Storage` (`Nx.UI.Storage.csproj:9` refs `Nx.UI.Core`; referenced by `Nx.Shell`).
- Verified S4: `build-and-packages.md:16` (locked project table) lists only `client/Nx.Socket` and says nothing about `client/Nx.Client.Sessions`; the table has no `wasm/` row at all although `wasm/Nx.Web/Nx.Web.csproj:1` (`Microsoft.NET.Sdk.BlazorWebAssembly`) and `wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj:8` (refs `Nx.Socket`) are locked projects (`AGENTS.md:22,38`). Neither project sets `PublishAot` (`grep` on both csproj files returns nothing).
- Verified S5: test layout trees omit `tests/client/Nx.Client.Sessions.Tests` (exists: `tests/client/Nx.Client.Sessions.Tests/Nx.Client.Sessions.Tests.csproj`; listed in `AGENTS.md:39`): `solution-layout-and-mvvm.md:27-31` and `avalonia-client/SKILL.md:91-92`.
- Verified S6: `.agents/skills/identity-and-deployment/reference/deployment-topologies.md:57` lists services `proxy`, `nx-host`, `nx-sidecar`, `nx-connector-zalo`, `nx-connector-messenger`, `nx-fcm`. `deploy/docker-compose.yml` defines `postgres` (:14), `postgres-roles-init` (:30), `migrate-init` (:53), `object-storage` (:68, profile `self-host-storage`), `object-storage-init` (:86), `host` (:106), `sidecar` (:132), `connector-zalo` (:148, profile `omnichannel`), `connector-messenger` (:172, profile `omnichannel`), `fcm` (:182, profile `push`), `cloudflared` (:204). There is no `proxy` service and no `nx-` prefix.
- Verified S7: `deployment-topologies.md:62` lists a volume `nx-config`; compose volumes are `nx_postgres_data`, `nx_host_identity`, `nx_seaweedfs_data` (`deploy/docker-compose.yml:214-217`). `deployment-topologies.md:66` says "Only `proxy` (443) and the Nalix TCP port are published"; `deploy/docker-compose.yml:2` says no service publishes host ports (ingress is `cloudflared`; `docs/deploy/cloudflare-tunnel.md:3` "Không mở cổng inbound nào").
- Verified S8: `.agents/skills/identity-and-deployment/SKILL.md:54` lists the self-host compose as `Nx.Host`, `Nx.Sidecar`, `Nx.Connector.Zalo`, `Nx.Connector.Messenger`, PostgreSQL, SeaweedFS (or local disk), "plus a TLS reverse proxy". It omits `Nx.FCM` (`deploy/docker-compose.yml:182`) and the shipped ingress is `cloudflared` (`:204`), not a reverse-proxy service.
- Verified S9: the shared cross-cutting file lists omit the portal: `prompt-author/SKILL.md:21-22` and `prompt-orchestrate/SKILL.md:35` name `ShellApplication.cs` and `Strings*.resx` under `ui/` only; master also has `wasm/Nx.Web/Program.cs` (composition root) and `wasm/Nx.Web/Resources/Strings.resx` + `Strings.en.resx`. Two parallel portal prompts could collide.
- Verified S10: `.agents/skills/review-gates/SKILL.md:24` and `build-and-packages.md:41` mention/pin `global.json`, but no `global.json` exists on master (`git ls-tree -r --name-only origin/master | grep global.json` is empty). CI selects the SDK with `dotnet-version: "10.0.x"` (`.github/workflows/ci.yml:50`).
- Suspected: none beyond the owner questions below.

Brief inaccuracies the executor must not "re-fix": see the verified-true list above (the socket move, `wasm/`, `Nx.FCM`, `deploy/`, `.slnx` lists were already corrected by prompt 56).

## Tasks

Edit only the lines below (re-locate by the quoted text if numbers moved). Keep every other word of each file unchanged.

1. `AGENTS.md:21`: replace `sharing `ui/Nx.UI.{Core,Storage,Showcase,ViewModels,Components}`, `app/Nx.Shell`, and `client/Nx.Socket` with platform heads` with `sharing `ui/Nx.UI.{Core,Storage,ViewModels,Components}`, `client/Nx.{Socket,Client.Sessions}`, and `app/Nx.Shell` (plus `ui/Nx.UI.Showcase`, referenced only by `app/Nx.Desktop` and tests) with platform heads`. Do not touch the "no Browser WASM head" clause or any other decision text.
2. `solution-layout-and-mvvm.md:35`: replace the chain with `heads (`Nx.Desktop`, `Nx.Android`, `Nx.iOS`) → `Nx.Shell` → `Nx.UI.Components` → `Nx.UI.ViewModels` → `Nx.UI.Core` → `Nx.Contracts.*`; `Nx.Shell` also references `Nx.Socket`, `Nx.Client.Sessions` and `Nx.UI.Storage`.` (keep the surrounding "Dependencies point one way only … Nothing references a head." wording).
3. `build-and-packages.md:19`: replace `Client: `Nx.Contracts.*` ← `Nx.Socket` ← `Nx.UI.Core` ← `Nx.UI.ViewModels` ← `Nx.UI.Components` ← `Nx.Shell` ← `Nx.Desktop` / `Nx.Android` / `Nx.iOS`.` with `Client: `Nx.Contracts.*` ← `Nx.UI.Core` ← `Nx.UI.ViewModels` ← `Nx.UI.Components` ← `Nx.Shell` ← `Nx.Desktop` / `Nx.Android` / `Nx.iOS`; `Nx.Shell` also references `Nx.Socket` (← `Nx.Contracts.*`), `Nx.Client.Sessions` (← `Nx.Contracts.Common`, `Nx.Contracts.Identity`) and `Nx.UI.Storage` (← `Nx.UI.Core`). Admin portal: `Nx.Contracts.*` ← `Nx.Socket` ← `Nx.Web.ViewModels` ← `Nx.Web`.`
4. `build-and-packages.md:16`: change the first cell to `` `client/Nx.{Socket,Client.Sessions}`, `app/Nx.{Shell,Desktop,Android,iOS}` `` and the second cell to additionally say `Nx.Client.Sessions` (session lifecycle state machine; no Nalix, no Avalonia)`; insert immediately after that row a new row: `| `wasm/Nx.{Web,Web.ViewModels}` | Blazor WebAssembly admin portal (`Nx.Web`, `Microsoft.NET.Sdk.BlazorWebAssembly`, static site) and its UI-free ViewModels; talks to `Nx.Host` only through `Nx.Socket` | `IsAotCompatible=true` inherited from root props; no `PublishAot` |`. (Before writing the AOT cell run `git grep -n IsAotCompatible origin/master -- wasm Directory.Build.props`; if a portal csproj overrides it, copy the real value.)
5. `solution-layout-and-mvvm.md:27-31` and `avalonia-client/SKILL.md:91-92`: add the line `Nx.Client.Sessions.Tests/  # xunit 2.9.x; session lifecycle state machine tests` (second file: `tests/client/Nx.Client.Sessions.Tests  Nx.Client.Sessions unit tests`) directly under the `Nx.Socket.Tests` entry, matching each file's existing alignment.
6. `deployment-topologies.md:57`: replace the sentence starting `Services:` with ``Services (`deploy/docker-compose.yml`): `postgres` (:14), one-shot `postgres-roles-init` (:30) and `migrate-init` (:53), `host` (:106), `sidecar` (:132), `connector-zalo` (:148) and `connector-messenger` (:172) (profile `omnichannel`), `fcm` (:182, profile `push`), `cloudflared` (:204), and optionally `object-storage` (:68) + `object-storage-init` (:86) (SeaweedFS, profile `self-host-storage`; or `NX_STORAGE=local`).``
7. `deployment-topologies.md:62`: delete `, `nx-config``, leaving the three real volumes `nx_postgres_data`, `nx_seaweedfs_data`, `nx_host_identity`. `deployment-topologies.md:66`: replace with `- No service publishes a host port (`deploy/docker-compose.yml:2`); ingress is the Cloudflare Tunnel (`cloudflared`, `docs/deploy/cloudflare-tunnel.md`); postgres/object-storage stay on the internal network.` Do **not** edit lines 8, 12, 23-26 (reverse-proxy rows); see Owner question 1.
8. `identity-and-deployment/SKILL.md:54`: replace `` `Nx.Connector.Messenger`, PostgreSQL, SeaweedFS (or local disk), plus a TLS reverse proxy.`` with `` `Nx.Connector.Messenger`, `Nx.FCM` (optional, profile `push`), PostgreSQL, SeaweedFS (or local disk), plus a `cloudflared` tunnel for ingress (`deploy/docker-compose.yml`).``
9. `prompt-author/SKILL.md:21-22` and `prompt-orchestrate/SKILL.md:35`: append the portal files to the shared cross-cutting lists: `wasm/Nx.Web/Program.cs` to "Host composition roots" and `wasm/Nx.Web/Resources/Strings*.resx` to "Shared localization resources" (prompt-orchestrate: add `wasm/Nx.Web/Program.cs` next to `ShellApplication.cs` and note `Strings*.resx` covers both `ui/` and `wasm/`).
10. `review-gates/SKILL.md:24` and `build-and-packages.md:41`: make them true without adding a file. In `review-gates` remove `, `global.json`` from the row. In `build-and-packages.md:41` replace the bullet with `- The .NET 10 SDK is selected by CI with `dotnet-version: "10.0.x"` (`.github/workflows/ci.yml`); no `global.json` is committed (Owner question 2).`
11. Run the `Definition of done` greps; any hit means a missed edit. Commit on branch `docs/88-agents-and-skills-match-repository-layout` cut from fresh `origin/master`: `docs(execution): prompt 88 — agent docs match repository layout [exec/88]` and open a draft PR. Check `git ls-remote origin "refs/heads/*/88-*"` first; if another branch took `88`, stop and report.

## Constraints

- Docs only; locked decisions in `AGENTS.md:7-26` keep their meaning word for word. If an edit would change what is allowed or forbidden (not just what exists), stop and raise a `blocked` issue (`do-not-do`, `review-gates`).
- Plausible wrong fix: rewriting "no Browser WASM head" to allow a WASM chat head, or saying the portal is served by the Sidecar/`Nx.Host`. Both are wrong: the clause is about the Avalonia chat client, and the portal is a Cloudflare Pages static site (`docs/deploy/admin-portal.md:3`).
- Plausible wrong fix 2: adding `global.json`, a `proxy` service, or a root `.slnx` to make the docs true. Never change code, compose, or CI here.
- Do not edit `ARCHITECTURE.md`, `README.md`, `CONTRIBUTING.md`, `docs/deploy/**` or any other file outside `Declared paths`; they are listed as follow-ups in `Out of scope`.
- Cite only `origin/master`; never invent a path. If a quoted old text is not found verbatim, re-derive it from master and record the difference in the PR description.

## Definition of done

- [ ] `AGENTS.md:21` names `client/Nx.{Socket,Client.Sessions}` and states `ui/Nx.UI.Showcase` is referenced only by `app/Nx.Desktop` and tests; `git diff origin/master -- AGENTS.md` shows no other line changed.
- [ ] `grep -rn 'Nx.Socket` ← `Nx.UI.Core' .agents` and `grep -rn 'Nx.UI.Core` → `Nx.Socket' .agents` return no match (stale chain gone).
- [ ] `build-and-packages.md` has a row containing `wasm/Nx.{Web,Web.ViewModels}` and the row at `:16` contains `Nx.Client.Sessions`.
- [ ] `grep -rn 'Client.Sessions.Tests' .agents/skills/avalonia-client` returns at least 2 matches.
- [ ] `grep -rnE '`nx-(host|sidecar|connector-zalo|connector-messenger|fcm)`|nx-config|Only `proxy`' .agents AGENTS.md` returns no match.
- [ ] `grep -n 'cloudflared' .agents/skills/identity-and-deployment/SKILL.md .agents/skills/identity-and-deployment/reference/deployment-topologies.md` matches both files; `grep -n 'Nx.FCM' .agents/skills/identity-and-deployment/SKILL.md` matches.
- [ ] `grep -rn 'wasm/Nx.Web/Program.cs' .agents/skills/prompt-author/SKILL.md .agents/skills/prompt-orchestrate/SKILL.md` matches both files.
- [ ] `grep -rn 'global.json' .agents AGENTS.md` returns only the single `no global.json is committed` mention.
- [ ] Sweep proving no stale path remains (each must print nothing): `grep -rnE 'app/Nx\.(Socket|Client)' AGENTS.md .agents`; `grep -rnE '(^|[^/])docker-compose[A-Za-z.-]*\.ya?ml' AGENTS.md .agents | grep -v 'deploy/'`; `grep -rniE 'minio|dapper\.aot' AGENTS.md .agents | grep -viE 'no dapper|forbid|never'`; `grep -rnE 'tests/app/Nx\.Socket' AGENTS.md .agents`.
- [ ] Existence check: every path-like token in the changed lines resolves — for each of `client/Nx.Socket client/Nx.Client.Sessions wasm/Nx.Web wasm/Nx.Web.ViewModels satellites/Nx.FCM tests/client/Nx.Client.Sessions.Tests tests/wasm/Nx.Web.Tests deploy/docker-compose.yml deploy/docker-compose.dev.yml wasm/Nx.Web/Program.cs wasm/Nx.Web/Resources/Strings.resx`, `git cat-file -e origin/master:<path>` (or `git ls-tree origin/master <dir>`) exits `0`.
- [ ] `git diff --name-only origin/master` lists only files under `AGENTS.md`, `.agents/skills/**/*.md`, and this prompt. No CI is required for a docs-only PR (no `dotnet` build/test commands apply).

## Verification

```pwsh
# Docs only: no dotnet build/test. Run the greps from "Definition of done", then:
git fetch origin master
git diff --name-only origin/master
git diff origin/master -- AGENTS.md
```

## Out of scope

- Code, compose files, CI, `Nx.sln`/`.slnx`, adding `global.json` or a reverse-proxy service.
- `ARCHITECTURE.md` (diagram `:7-16` and principle `:24-25` omit `Nx.FCM`, `Nx.Client.Sessions`, the admin portal and the Sidecar local-storage route; `README.md` is already correct) — follow-up prompt if the owner wants it.
- `docs/deploy/**` wording and the reverse-proxy rows `deployment-topologies.md:8,12,23-26` (Owner question 1).
- `tests/Nx.Tests.slnx` omits `Nx.Server.TestDoubles` (referenced by `Nx.Application.Tests` and `Nx.Host.Tests`), `Nx.Android` and `Nx.iOS`; this is a solution-file matter, not documentation.

## Owner questions

1. The skills describe a TLS reverse proxy (Caddy/Traefik/nginx, "TBD default") and a published Nalix TCP port for self-host (`deployment-topologies.md:8,12,23-26,66`), while the shipped compose uses only a Cloudflare Tunnel and publishes no host port (`deploy/docker-compose.yml:2,204`). Is the reverse-proxy / raw TCP topology still a supported self-host option (then keep those rows and mark them "alternative"), or should they be removed? Tasks 7-8 only describe the shipped compose.
2. `global.json` is documented but absent. Add it in a separate prompt, or keep the "CI uses `10.0.x`" wording from task 10?
