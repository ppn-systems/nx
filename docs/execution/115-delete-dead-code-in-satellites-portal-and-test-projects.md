# 115 — Delete the dead code left in the satellites, the admin portal and the sidecar test project

> **Type:** refactor
> **Scope:** `satellites/Nx.Connector.Zalo`, `wasm/Nx.Web` + `wasm/Nx.Web.ViewModels`, `tests/satellites/Nx.Sidecar.Tests` (project file only). Deletion only. No wire, contract, golden-manifest, migration, workflow, compose or deploy-file change; no behaviour, visual or log-output change (one log message that nothing ever emits disappears).
> **Depends on:** none. Prompts 87, 89, 96 and 108 run concurrently; this prompt declares none of their files (see Declared paths and "Deferred").
> **Branch:** `refactor/115-delete-dead-code-in-satellites-portal-and-test-projects`
> **Migration:** none. **Contracts / wire:** none (`WireProtocol.Version` stays `1`; `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` byte-identical). **New packages:** none (one `PackageReference` removed).
> **Commit read:** `origin/master` at `5c69d080216eb0a478650f02ba963da3b602e865013261ed9ca2b99eefa28e89`. Every `path:line` below was read with `git show origin/master:<path>` / `git grep -n <pattern> origin/master -- <paths>`. The working tree lags master: re-run each evidence command after `git fetch origin master` and **match on the quoted text, not the line number**; if a command no longer prints exactly what is stated, drop that item and say so in the PR body.
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Internal/Logging.cs`
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloRuntimeRegistry.cs`
> - `tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj`
> - `wasm/Nx.Web.ViewModels/Screens/AuditDetail.cs`
> - `wasm/Nx.Web/Resources/Strings.resx`
> - `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/wwwroot/css/components.css`
> - `wasm/Nx.Web/_Imports.razor`
> - `docs/execution/115-delete-dead-code-in-satellites-portal-and-test-projects.md`
>
> Not declared, do not edit: `contracts/**`, `tests/contracts/**` (golden manifest), `tests/architecture/**`, `.github/**`, `deploy/**`, `Directory.Build.props`, `Directory.Packages.props`, `Nx.sln`, every `*.slnx`, `.gitignore`, `.dockerignore`, `docs/**` other than this file, `.agents/**`, `ARCHITECTURE.md`, `wasm/Nx.Web/README.md`, `wasm/Nx.Web/wwwroot/_headers`, `_redirects`, `service-worker*.js`, `satellites/Nx.Sidecar/**` (prompt 96 owns `Endpoints`, `Serialization`, `Storage`; nothing dead was found elsewhere in it), `satellites/Nx.Connector.Messenger/**`, `satellites/Nx.FCM/**`, every other test file, `server/**`, `client/**`, `app/**`, `ui/**`. Any needed edit outside the list is a blocker issue, not an ad-hoc change.

## Context

The owner asked to research and delete dead code. This prompt covers `satellites/`, `wasm/`, `contracts/`, the repo-level files and their tests. The area is already clean: warnings are errors with every analyzer at `warning` (see Finding 1), so unused private members, unused usings, unused locals and uninstantiated internal types cannot compile today. What survives is only what analyzers cannot see: public/internal members nobody calls, one unused test-project package, one unused localization key pair, five CSS rules no markup uses, and three Razor `@using` lines. Everything on the wire (packets, opcodes, enum values, `[SerializeOrder]` fields) is **kept**: the golden manifest is append-only and `WireProtocol.Version` is compared with `==` (`contracts/Nx.Contracts.Common/WireProtocol.cs:15`). The contracts findings are a report for the owner, not tasks (Findings 8-9). Eleven items, nine files, six small commits: one PR.

## Findings

Every item is **Verified** on `origin/master` unless marked Suspected. "Hits" is the number of `git grep` result lines.

1. **Analyzer status (why only these items exist).** `Directory.Build.props:8-11` sets `TreatWarningsAsErrors=true`, `EnforceCodeStyleInBuild=true`, `AnalysisLevel=latest-recommended`, `EnableNETAnalyzers=true`; `.editorconfig:250` and `:347` set `dotnet_analyzer_diagnostic.severity = warning`, so IDE0005 (unused using), IDE0051/IDE0052 (unused/unread private member), IDE0060 (unused parameter), CA1812 (uninstantiated internal class), CA1823 (unused private field), CS0168/CS0219 are build errors in every project of this area. `.editorconfig` downgrades only `CA1707`, `CA1852`, `CA1848`, `CA2254`, `IDE0001`, `IDE0028`, `IDE0032`, `IDE0078`, `IDE0290`, `IDE0301` (none concern unused code). Not detected by any analyzer, and therefore the only candidates: public/internal members and `[LoggerMessage]` partial methods without callers, `.csproj` references, `.resx` keys, CSS, Razor `@using`. `contracts/` imports the same props (`contracts/Directory.Build.props:2`).
2. **Dead log message.** `satellites/Nx.Connector.Zalo/Internal/Logging.cs:35-36`: `[LoggerMessage(EventId = 5207, ... Message = "Could not start a login for account {ChannelAccountId} ({Reason}).")] public static partial void LoginFailed(...)`. Evidence: `git grep -nw LoginFailed origin/master -- . ':!docs'` prints **1 hit** (the declaration). No test reads `5207`: `git grep -n 5207 origin/master -- tests satellites` prints 1 hit (the attribute). The EventId uniqueness test (`tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:676-727`) only rejects duplicates and missing ids, so a gap is fine.
3. **Dead registry method.** `satellites/Nx.Connector.Zalo/Runtime/ZaloRuntimeRegistry.cs:64-65`: `public bool IsRunning(Guid channelAccountId) => _entries.TryGetValue(...) && !entry.Runtime.IsStopped;`. Evidence: `git grep -nw IsRunning origin/master -- satellites tests/satellites` prints **1 hit** (the declaration). The only other registry predicates are `IsManaged` (used at `ZaloConnectorSupervisor.cs:165,207`) and `GetSession`. `ZaloAccountRuntime.IsStopped` stays used (`tests/satellites/Nx.Connector.Zalo.Tests/ZaloAccountRuntimeTests.cs:75`), so no knock-on orphan.
4. **Dead portal property.** `wasm/Nx.Web.ViewModels/Screens/AuditDetail.cs:23-24`: `/// <summary>Gets the keys rendered as labelled lists.</summary> public static IReadOnlyList<string> KnownKeys => s_knownKeys;`. Evidence: `git grep -nw KnownKeys origin/master -- . ':!docs'` prints **1 hit**. The backing field `s_knownKeys` stays (used by `Parse`, `AuditDetail.cs:50`).
5. **Unused localization key pair.** `Common_Loading` at `wasm/Nx.Web/Resources/Strings.resx:62` ("Đang tải…") and `Strings.en.resx:62` ("Loading…"). Evidence: `git grep -n Common_Loading origin/master -- . ':!docs/execution'` prints **2 hits** (the two resx lines). Loading placeholders use `State_Loading` (`Pages/Roles.razor:43`, `Pages/Channels.razor:104`, `Pages/ChannelRouting.razor:24`). Dynamic key families are **not** dead and stay: `Audit_Name_{n}` / `Audit_Sentence_{n}` (`AuditText.cs:35,38`), `Audit_Detail_{key}` (`Pages/Audit.razor:87`), `Channels_Reason_{reason}` (`ChannelAccountsScreen.cs:110`), `Channels_Login_{phase}` (`ZaloLoginDialog.razor:66`), `Routing_Mode_*` / `Routing_Online_*` (`ChannelRouting.razor:59-71,172-184`). A scripted check of all 301 keys found exactly 56 without a literal reference and 55 of them belong to those families. `LocalizationParityTests` (`tests/wasm/Nx.Web.Tests/LocalizationParityTests.cs:21,33`) only compares the two files with each other and checks razor keys exist, so removing one pair from both files keeps both green.
6. **Five CSS rules no markup uses** in `wasm/Nx.Web/wwwroot/css/components.css` (neither `.razor`, `.html`, `.js`, `e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, nor any test mentions them; the three CSS-reading tests only assert `:focus-visible`, `prefers-reduced-motion`, the 899.98px breakpoint and token-only colours after `/* Channel account manager`, `ThemeTokensTests.cs:34-48`, `ChannelManagerAssetsTests.cs:34-52`):
   - `.grow` (`:44`): `git grep -nE '(^|[^-_a-z])grow([^-_a-z]|$)' origin/master -- 'wasm/*.razor' 'wasm/*.html' 'wasm/*.js' 'wasm/*.cs'` prints 0 hits (the existing `field--grow`, `Audit.razor:17,27,37`, is a different class and stays).
   - the selector aliases `button.primary, button.danger, button.link` (`:63`, the rule is `.btn, button.primary, button.danger, button.link {`): `git grep -nE 'class="(primary|danger|link)"' origin/master -- wasm` prints 0 hits; every button uses `btn btn--*`.
   - `.field__error` (`:116` shared selector, and the override at `:118`): `git grep -n field__error origin/master -- wasm tests` prints 2 hits, both in `components.css`. Errors are rendered with `p.error` (`:116-117`), which stays.
   - `.state__text` (`:175`): `git grep -n state__text origin/master -- wasm tests` prints 1 hit.
   - `.pager__info` (`:213`): `git grep -n pager__info origin/master -- wasm tests` prints 1 hit (`.pager` itself stays).
7. **Three unused Razor imports** in `wasm/Nx.Web/_Imports.razor`: `@using System.Net.Http` (`:1`; the portal has no `HttpClient`, `wasm/Nx.Web/README.md` rule 5: `git grep -nE 'HttpClient|HttpMethod|HttpRequestMessage' origin/master -- 'wasm/*.razor' 'wasm/*.cs'` prints 0 hits), `@using Microsoft.AspNetCore.Components.Forms` (`:3`; `git grep -nE 'EditForm|InputText|InputCheckbox|InputSelect|InputNumber|InputDate|EditContext|ValidationMessage|FieldIdentifier' origin/master -- wasm` prints 0 hits), `@using Nx.Web.Pages` (`:13`; no component refers to a page type: `git grep -nE 'Pages\.|typeof\(.*(Index|Login|Members|Roles|Audit|Sessions|Channels|ChannelRouting)\)' origin/master -- 'wasm/Nx.Web/*.razor' 'wasm/Nx.Web/*.cs'` prints 0 hits). The other twelve imports have users (`Routing`: `NavLink`, `Router`, `LocationChangedEventArgs`, `MainLayout.razor:38,107`, `App.razor:1`; `JSInterop`: `IJSRuntime`, `MainLayout.razor:6`; `Nx.Web.Components`: `BrandMark`, `ToastHost`, ...; `Nx.Web.Services`: `ToastService`). **Suspected (confidence medium):** an implicit user of the Forms/Http/Pages namespaces that grep cannot see (a Razor-generated reference). The cheap check is the build: a missing import is a compile error, never a silent change. If `Nx.Web.csproj` fails to compile, restore only the failing line and report it.
8. **Unused test-project package.** `tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj:13`: `<PackageReference Include="Microsoft.Extensions.TimeProvider.Testing" />`. Evidence: `git grep -nE 'FakeTimeProvider|Microsoft\.Extensions\.Time\.Testing' origin/master -- tests/satellites/Nx.Sidecar.Tests` prints 0 hits; the only `TimeProvider` use is `TimeProvider.System` (`PresignEndpointTests.cs:27`). The version stays in `Directory.Packages.props` (nine other test projects use it).
9. **Contracts: nothing deletable.** (a) Every one of the 159 packets in `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` has a server handler (C2S) or a server emitter (S2C) in `server/**`, and every contract type is referenced outside `contracts/`: both checked by script (`git grep -nw <TypeName> origin/master -- server client app ui wasm satellites`, each type >= 2 hits outside `contracts/` and `tests/`). Nothing is "no handler and no sender". (b) The golden test (`WireManifestGoldenTests.cs:30-62`) reflects over **every** `IPacket` class in every `Nx.Contracts.*.dll` and pins opcode, full type name and each `[SerializeOrder]` field, so deleting any packet or field fails it, and the manifest may only grow. (c) Contract enums are wire values (`ContactsChangeKind`, `SessionRevokeReason`, `PushDevicePlatform`, ...): 11 members have no qualified use in production code (`SessionRevokeReason.OrganizationSuspended = 4` and `RoleChanged = 6` have none anywhere, tests included); they stay. (d) Non-packet members of contracts: only the `Create()` factories on the `*Wire` types and the `*OpCode` constants exist, all used by the Nalix generator or the packets. `git grep -nE 'public (static|const)' origin/master -- contracts` minus those finds nothing. (e) Both `PackageReference`s (`Nalix.Codec`, `Nalix.Abstractions`) of all five contracts projects are used by at least one file (`using Nalix.Codec...` in 159 files, `using Nalix.Abstractions...` in 186).
10. **Reviewed and kept (false positives; do not delete).**

| Item | Where | Why kept |
|:--|:--|:--|
| `ZaloInboundMapper.Duplicates`, `.DroppedGroups` | `Inbound/ZaloInboundMapper.cs:47,49` | test-observed counters (`ZaloInboundEnqueueIntegrationTests.cs:37`, `ZaloInboundMapperTests.cs:82`); deleting them would orphan `_duplicates` / `_droppedGroups` (IDE0052) and weaken tests |
| `ZaloOutboundSender.ClaimLease` | `Outbound/ZaloOutboundSender.cs:92` | `internal` on purpose for the invariant test added by prompt 100 |
| `PushPayloadBuilder.AllowedKeys` | `satellites/Nx.FCM/Payload/PushPayloadBuilder.cs:10` | the privacy allow-list the sentinel test asserts |
| `LoadSequence.Latest` | `wasm/Nx.Web.ViewModels/Screens/LoadSequence.cs:8` | read by `LoadSequenceTests` |
| `BrowserCrossTabLock.Runner`, `BrowserSessionVault.StorageListener` | `wasm/Nx.Web/Services/*` | `[JSInvokable]` targets called from `session.js` |
| `LocalObjectStorageEndpoints`, `PresignEndpoints` | `satellites/Nx.Sidecar/Endpoints/*` | mapped by extension methods in `Program.cs:59-62`; prompt 96 owns the folder |
| `SSH.NET`, `Xamarin.AndroidX.Lifecycle.Process` `PackageVersion` | `Directory.Packages.props:76` and the Android block | zero direct references on purpose: transitive-pinning entries with an explanatory comment (NU1903 / NU1608) |
| CSS `.cluster--end`, `.card--flush`, `.field--invalid`, `.skeleton--title`, `.toast--error`, `.toast--info`, `.brand-mark--md`, tokens `--brand-100/200/300/600/700/900`, `--space-8` | `components.css`, `tokens.css` | documented component/token catalogue in `wasm/Nx.Web/README.md:60-84` (`ToastKind.Error/Info`, default `BrandMark` size `md`); README is declared by prompt 89, so the catalogue is not edited here. Owner question 2 |
| `.badge--success/--warning`, `.brand-mark--sm/--lg`, `.toast--success` | `components.css` | composed at runtime (`Channels.razor:72`, `Members.razor:67,334-341`, `BrandMark.razor:3`, `ToastHost.razor:7`) |
| `wasm/Nx.Web/e2e/smoke.mjs` | | manual script documented in the README and the admin-portal skill; not run by CI by design |
| `_headers`, `_redirects`, `service-worker.js`, `service-worker.published.js`, `appsettings.json`, `version.json`, `manifest.webmanifest`, every `wwwroot/img/*`, `docs/assets/*` | | Cloudflare Pages / service worker / index.html / `Nx.UI.Components.csproj:20-21` reference them (`git grep -c <name>` >= 2 outside the file for each image) |
| `satellites/Nx.Connector.Messenger` (skeleton `Program.cs`: one `Console.WriteLine`), its `Microsoft.Extensions.Logging.Console` package and three project references | | v1 satellite named in `AGENTS.md`; built by `deploy/docker/connector-messenger.Dockerfile`, compose service `connector-messenger`, CI Native AOT job and `LayerDependencyTests.cs:47`. Unused today, needed by the real implementation. Owner question 1 |
| `FACEBOOK_APP_SECRET`, `FACEBOOK_VERIFY_TOKEN`, `NX_OMNI_SECRET_KEY` in `deploy/.env.example` | | no reader in code yet (webhook not built); documented for the owner's future configuration |
| `.github/release-drafter.yml`, `labels.yml`, `CODEOWNERS`, issue/PR templates | | read by their workflows / GitHub by convention |
| `tests/server/Nx.Server.TestDoubles` in no `.slnx` | | prompt 108 Task 1 adds it |

11. **Deferred (dead or suspicious, but the file is declared by a prompt running now; do not touch).**

| Item | File | Owner prompt | Note |
|:--|:--|:--|:--|
| `.env.example` keys `NX_WS_ALLOWED_ORIGINS`, `NX_SELF_HOST_STORAGE`, `NX_S3_SSE`, `NX_ZALO_MEDIA_MAX_BYTES`, `NX_ZALO_MEDIA_HOST_SUFFIXES` are not in the `env:` block of `deploy.yml:40-82`, so the loop at `deploy.yml:143-152` writes them empty | `.github/workflows/deploy.yml` | 89 | not dead code but a possible wiring gap; report to the owner |
| `CLOUDFLARED_RELEASE: "2025.11.1"` (`deploy.yml:40`) next to the `CLOUDFLARED_VERSION` variable (`:64`) | `.github/workflows/deploy.yml` | 89 | two sources for the same version |
| Compose line-number citations in skills | skills | 87, 108 | already theirs |

   Everything else searched found nothing: no commented-out code (`git grep -nE '^\s*//\s*(var|string|int|await|if \(|return|public|private)' origin/master -- satellites wasm contracts tests/satellites tests/wasm tests/contracts` prints 0 hits), no `[Obsolete]`, no `#if false`, no skipped tests, no `.gitkeep`/`Class1.cs`, no unused test helper (members of all nine helper files in `tests/satellites` and `tests/wasm` have users or are interface implementations), no unrouted Razor component, no unused JS function, no unreferenced `wwwroot` asset, no `Directory.Packages.props` entry without reference other than the two documented pins, no solution entry pointing to a missing project, no Dockerfile outside `packages.yml:26`/`:117`, no compose service without image/Dockerfile.

## Tasks

Re-run each Finding's evidence command first (Step 0); then one commit per task, message `refactor(<area>): ...`. No task changes a behaviour.

**Task 1 — Zalo connector (commit 1).**
- `satellites/Nx.Connector.Zalo/Internal/Logging.cs`: delete the `LoginFailed` attribute and method (lines 35-36) and one adjoining blank line. Do not renumber the other EventIds.
- `satellites/Nx.Connector.Zalo/Runtime/ZaloRuntimeRegistry.cs`: delete `IsRunning` (lines 64-65) and one adjoining blank line.
- Check: `git grep -nwE 'LoginFailed|IsRunning' -- satellites tests/satellites` prints nothing.

**Task 2 — Sidecar test project (commit 2).** `tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj`: delete line 13 (`Microsoft.Extensions.TimeProvider.Testing`). Do not touch `Directory.Packages.props`.

**Task 3 — Portal view-model (commit 3).** `wasm/Nx.Web.ViewModels/Screens/AuditDetail.cs`: delete the `KnownKeys` summary and property (lines 23-24) and one adjoining blank line. Keep `s_knownKeys`.

**Task 4 — Portal resources (commit 4).** Delete the `Common_Loading` `<data>` line from `wasm/Nx.Web/Resources/Strings.resx` and from `Strings.en.resx` (line 62 in both). Both files in the same commit.

**Task 5 — Portal CSS (commit 5), `wasm/Nx.Web/wwwroot/css/components.css`:**
- delete line 44 (`.grow { flex: 1 1 auto; }`);
- line 63: `.btn, button.primary, button.danger, button.link {` becomes `.btn {`;
- line 116: `.field__error, p.error {` becomes `p.error {` (same declarations);
- delete line 118 (`.field__error { padding: 0; ... }`);
- delete line 175 (`.state__text`) and line 213 (`.pager__info`).
Keep every comment header (`/* Form fields. */`, `/* Pager / load more. */`, ...). Do not touch any other rule, `tokens.css` or `layout.css`.

**Task 6 — Razor imports (commit 6).** `wasm/Nx.Web/_Imports.razor`: delete the three lines `@using System.Net.Http`, `@using Microsoft.AspNetCore.Components.Forms`, `@using Nx.Web.Pages`. If the build in Verification fails on one of them, restore exactly that line, note it in the PR body and keep the rest.

## Constraints

- Deletion only: `git diff --stat origin/master...HEAD` shows only removed lines, plus the three one-line rewrites in Task 5 (`:63`, `:116`) which remove a selector alias. No renamed symbol, no moved file, no new test. Rewriting a line is allowed only where this prompt says so (`do-not-do`: no wire change; `review-gates` Gate 1).
- **Wire:** no packet, opcode, enum value, `[SerializeOrder]` field or contract file is touched; `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` must be byte-identical (`git diff --quiet origin/master...HEAD -- tests/contracts contracts`); `WireProtocol.Version` unchanged (`review-gates` protocol rules, `do-not-do` "Reorder, renumber, retype, or remove a shipped `[SerializeOrder]` field").
- **Wrong fixes to avoid:** deleting the "contracts with no client sender" packets (16 server handlers have no client caller; they are wire contracts the owner decides on separately, see report); deleting the `Messenger` skeleton or its references; "cleaning" `Directory.Packages.props` pins; deleting documented CSS/token catalogue entries; removing `Duplicates` / `DroppedGroups` / `ClaimLease` / `AllowedKeys` / `Latest` because only tests read them; deleting dynamic localization keys that only look unused to a literal grep; adding `[SuppressMessage]`, `<NoWarn>` or `#pragma` to make a build pass (`csharp-aot`).
- AOT/trim safety: nothing deleted is a trimmer root or a source-generator input. `Nx.Web.csproj`'s `TrimmerRootAssembly` list and every `[JsonSerializable]` stay (`csharp-aot`).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Keep the PR draft; the PR body lists, per item, the evidence command and its hit count before and after.

## Definition of done

- [ ] `git diff origin/master...HEAD --numstat` shows `0` added lines for every file except `components.css` (exactly 2 added lines: the rewritten `:63` and `:116`, each paired with 1 removed line) and this prompt file.
- [ ] `git diff --name-only origin/master...HEAD` lists only the nine Declared paths; `git diff --quiet origin/master...HEAD -- contracts tests/contracts tests/architecture .github deploy Directory.Packages.props Directory.Build.props '*.sln' '*.slnx'` exits `0`.
- [ ] `git grep -nwE 'LoginFailed|IsRunning|KnownKeys|Common_Loading' -- satellites wasm tests` prints nothing; `git grep -nE 'FakeTimeProvider' -- tests/satellites/Nx.Sidecar.Tests` still prints nothing and the project builds without the package.
- [ ] `git grep -nE '\.grow\b|button\.primary|button\.danger|button\.link|field__error|state__text|pager__info' -- wasm/Nx.Web/wwwroot` prints nothing.
- [ ] `dotnet build` of `satellites/Nx.Connector.Zalo`, `satellites/Nx.Sidecar`, `satellites/Nx.FCM`, `satellites/Nx.Connector.Messenger`, `wasm/Nx.Web.ViewModels` and `wasm/Nx.Web` in `-c Release` each print `0 Warning(s)` and `0 Error(s)`.
- [ ] `dotnet test` of `Nx.Connector.Zalo.Tests`, `Nx.Sidecar.Tests`, `Nx.FCM.Tests`, `Nx.Web.Tests`, `Nx.Contracts.Tests` and `Nx.Architecture.Tests` pass with the same test counts as `origin/master` (state both numbers in the PR body; `Nx.Web.Tests` includes `LocalizationParityTests.Resx_VietnameseAndEnglish_HaveIdenticalKeySets` and `Razor_LocalizerKeys_ExistInBothResx`, `ThemeTokensTests`, `CspGuardTests`).
- [ ] `dotnet format <project> --verify-no-changes` exits `0` for the four touched projects (`Nx.Connector.Zalo`, `Nx.Web.ViewModels`, `Nx.Web`, `Nx.Sidecar.Tests`).
- [ ] CI on the final head: `Build & Test (ubuntu-latest)` and `(windows-latest)` green, all five `Native AOT publish (...)` jobs and `Mobile head (android)` green, and the portal publish job in `deploy-admin.yml` unchanged in outcome (the service worker asset manifest is regenerated by the build; no hash is hand-edited).

## Verification

```pwsh
# Run sequentially. Never in parallel, never on Nx.sln, always the .csproj.
git fetch origin master
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet format satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj --verify-no-changes
dotnet format wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj --verify-no-changes
dotnet format wasm/Nx.Web/Nx.Web.csproj --verify-no-changes
dotnet format tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj --verify-no-changes
```

The local environment cannot prove the Native AOT publishes or the Docker-gated integration tests (`S3MediaBlobStoreIntegrationTests`, `ZaloInboundEnqueueIntegrationTests`, `AwsS3ObjectUrlPresignerS3CompatTests`); say so in the PR body and let CI be the evidence (`review-gates` top rule).

## Out of scope

- Any packet, opcode, DTO or enum value, even one with no client sender. The 16 packets that have a server handler but no client sender or receiver (`ListAgentAvailability`/`Reply` 0x4024/0x4025, `SetAgentAvailability` 0x4026, `TakeConversation` 0x4028, `ReorderTags` 0x403A, `UpsertQuickReplyTopic`/`Reply` 0x4046/0x4047, `DeleteQuickReplyTopic` 0x4048, `QueryConversations`/`Reply` 0x4050/0x4051, `BulkMarkConversationsRead`/`Reply` 0x4056/0x4057, `RecallMessage` 0x4062, `ReactMessage` 0x4064, `SendTyping` 0x4066, `AgentAvailabilityChangedEvent` 0x4804) are listed for the owner in the author's report; retiring any of them is a separate wire decision.
- `.github/**`, `deploy/**`, `docs/deploy/**`, `wasm/Nx.Web/README.md`, `_headers` (prompts 87, 89, 96, 108); the deferred table in Finding 11.
- `satellites/Nx.Sidecar/**` (prompt 96), `server/**`, `client/**`, `app/**`, `ui/**` and their tests (other dead-code prompts).
- The Messenger skeleton, `.gitignore` entries that point to paths that do not exist (`!library/*.dll`, `!tools/screenshots/`, `!docs/screenshots/`, `resources/thirdparty/`), the unused design tokens and documented CSS variants (owner questions below).
- Any behaviour, visual or log-output change; any test added or removed.

## Owner questions

1. `satellites/Nx.Connector.Messenger` is a one-line skeleton with an unused `Microsoft.Extensions.Logging.Console` reference and three unused project references. Keep it as the placeholder for the Messenger outbound connector (this prompt's assumption), or delete the project, its Dockerfile, compose service, CI job and `LayerDependencyTests` entry as a separate prompt?
2. Keep the documented CSS/token catalogue entries nothing uses today (`.cluster--end`, `.card--flush`, `.field--invalid`, `.skeleton--title`, `.toast--error`, `.toast--info`, tokens `--brand-100/200/300/600/700/900`, `--space-8`)? This prompt keeps them because `wasm/Nx.Web/README.md` lists them as the component kit.
3. `.gitignore` contains four negations/paths for folders that do not exist (`!library/*.dll`, `!tools/screenshots/`, `!docs/screenshots/`, `resources/thirdparty/`): drop them in a later repo-hygiene prompt?
4. The 16 server-only omnichannel packets above: keep as the contract for the agent-availability, topic-management, query/bulk-read and typing/reaction/recall features the clients have not built yet, or retire them in a coordinated wire version bump?
