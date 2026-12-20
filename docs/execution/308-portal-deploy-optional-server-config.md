# 308 — Make the admin portal deploy variables optional (no default server)

> **Type:** fix
> **Scope:** `ci/deploy-admin`, `wasm/portal-config`, `docs/deploy`
> **Depends on:** none (prompts 298 and 300 are merged)
> **Declared paths:**
> - `.github/workflows/deploy-admin.yml`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerConfigStatus.cs`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerOptions.cs`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerSelection.cs`
> - `wasm/Nx.Web.ViewModels/Session/AdminSession.cs`
> - `wasm/Nx.Web/Layout/ServerChoiceForm.razor`
> - `wasm/Nx.Web/README.md`
> - `docs/deploy/admin-portal.md`
> - `tests/wasm/Nx.Web.Tests/ServerOptionsTests.cs`
> - `tests/wasm/Nx.Web.Tests/ServerSelectionTests.cs`
> - `tests/wasm/Nx.Web.Tests/NoDefaultServerTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs`

## Context

The owner's production run of `.github/workflows/deploy-admin.yml` failed in "Validate runtime configuration" because `ADMIN_WEBSOCKET_URL` and `ADMIN_SERVER_PUBLIC_KEY` were unset. Since prompt 298 the key is optional (the browser confirms it through TOFU) and since prompt 300 the user can type any `wss://` server in the portal, so neither variable is needed to deploy. The owner wants to deploy without them. `ADMIN_WEBSOCKET_URL` stays recommended for production (it is the default server and removes a typing step). This prompt makes the workflow and the portal accept an unset default server: the portal opens the choose-server screen first (or reuses the server the user chose earlier). A non-empty but malformed URL or key stays a hard error. CSP (`connect-src 'self' wss:`) and storage rules do not change.

## Findings

- Verified: the validation step fails on an empty URL (`case ... wss://?*` and the host regex) and an empty key (64-hex check) — `.github/workflows/deploy-admin.yml:74-84`.
- Verified: the "Write runtime configuration" step already uses `jq -n --arg`, so empty values produce `""` — `.github/workflows/deploy-admin.yml:95-101`.
- Verified: the "Validate output" step also fails on an empty URL (`jq -e '.Server.WebSocketUrl | startswith("wss://")'`) — `.github/workflows/deploy-admin.yml:~126`. This is a second hard requirement the task must relax, otherwise the deploy fails one step later.
- Verified: `ServerOptions.Validate` returns `InvalidUrl` whenever `ServerEndpointNormalizer.TryNormalize` fails, including for empty text — `wasm/Nx.Web.ViewModels/Configuration/ServerOptions.cs:46-49`; the key check follows at `:51-54`.
- Verified: `AdminSession.StartAsync` maps every status other than `Valid`/`Unavailable` to `AdminState.ConfigurationError` — `wasm/Nx.Web.ViewModels/Session/AdminSession.cs:164-170`; `ConfigStatus` is computed once in the constructor (`:95`).
- Verified: `ServerSelection` already tolerates no configured server: `_hasConfigured` false gives the placeholder `wss://localhost/ws/` and an empty `HostKey` — `wasm/Nx.Web.ViewModels/Configuration/ServerSelection.cs:42-44`; `InitializeAsync` applies a stored choice (`:62-82`) and `ResetToConfiguredAsync` re-applies the placeholder (`:107-114`).
- Verified: `ServerTrust.ResolveAsync` calls `_selection.InitializeAsync` itself (`wasm/Nx.Web.ViewModels/Session/ServerTrust.cs:90`) and only uses the configured key when `_selection.IsConfiguredServer` (`:96`).
- Verified: `BeginChooseServer` is only legal from `SignedOut`/`ServerTrustRequired` and remembers `_stateBeforeChoosing` (default `SignedOut`); `CancelChooseServer` restores it — `AdminSession.cs:~176-200`. `MainLayout.razor:17-18` renders `ServerChoiceForm` for `AdminState.ChoosingServer`.
- Verified: `ServerChoiceForm.razor` always shows the Cancel button (`:20`), shows "Use configured server" whenever `!IsConfiguredServer` (`:24`), prefills the input with `Selection.InputText` and prints `DisplayHost` (`:11`) — all wrong when there is no server at all.
- Verified: `wasm/Nx.Web/Layout/ConfigError.razor:20-22` maps unknown statuses to `Config_InvalidUrl`, so a new status never reaches it if `StartAsync` handles it.
- Verified: `PortalViewModelStructureTests.DeployWorkflowOpensConnectSrcToWssOnly` already reads `deploy-admin.yml` (`tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs:208-215`); this is the place for workflow structure assertions.
- Verified: tests build `AdminSession` from `ServerOptions` + `ServerSelectionFixture.Create` + `InMemoryServerChoiceStore` + `ServerTrust` — `tests/wasm/Nx.Web.Tests/ChangeServerTests.cs:~215-230`, `ServerSelectionFixture.cs`.
- Verified: docs to update: `docs/deploy/admin-portal.md:14-22` (variables list, key section, `ADMIN_WEBSOCKET_URL` paragraph), troubleshooting bullet at `:61`; `wasm/Nx.Web/README.md:34`.
- Suspected (not declared here): `docs/deploy/secrets-and-variables.md:100-101,190-191` say "Required for admin portal"; that file is owned by in-flight prompt 304, so it is a follow-up. `scripts/gh-bootstrap-environments.sh:87-88` lists both as `reserved` and needs no change.

## Tasks

1. **Workflow validation** (`.github/workflows/deploy-admin.yml`, step "Validate runtime configuration"). Keep the `ADMIN_PAGES_PROJECT` check. Wrap the URL checks in `if [ -n "${ADMIN_WEBSOCKET_URL:-}" ]; then ... fi` keeping the existing `wss://?*` case and the `^wss://[A-Za-z0-9.-]+(:[0-9]{1,5})?(/[^[:space:]*]*)?$` regex unchanged. Wrap the key check in `if [ -n "${ADMIN_SERVER_PUBLIC_KEY:-}" ]; then ... fi` keeping the `^[0-9a-fA-F]{64}$` check. Treat whitespace-only as non-empty (do not trim), so a stray space is reported as malformed.
2. **Workflow output** (same file). "Write runtime configuration" stays as is (empty strings via `jq --arg`). In "Validate output" change the URL check to accept empty or `wss://`: `jq -e '.Server.WebSocketUrl | (. == "" or startswith("wss://"))'`; add `jq -e '.Server.PublicKeyHex | (. == "" or test("^[0-9a-fA-F]{64}$"))'` with its own error message. In "Job summary" print `${ADMIN_WEBSOCKET_URL:-not set (user chooses the server in the portal)}`. Do not touch the CSP rewrite or any other check.
3. **Status.** Add `NoDefaultServer = 5` to `ServerConfigStatus` with an XML doc: "No default server is configured (empty URL); the portal asks the user to choose one." Update the doc of `InvalidUrl` to "non-empty but not an absolute ws/wss URL".
4. **Options.** In `ServerOptions.Validate`: after the `Unavailable` check, if `string.IsNullOrWhiteSpace(this.WebSocketUrl)` then return `InvalidPublicKey` when the key is non-whitespace and malformed, otherwise `NoDefaultServer`; non-empty URL behaves exactly as today.
5. **Selection.** In `ServerSelection` add `public bool HasConfiguredServer => _hasConfigured;` and `public bool HasServer => _hostKey.Length > 0;`. Make `InputText` return `string.Empty` when `!HasServer` (so the form is not prefilled with the placeholder). Keep the placeholder URI only as the internal `WebSocketUri` fallback.
6. **Session.** In `AdminSession.StartAsync` handle `NoDefaultServer` before the `!= Valid` check: `await this.Selection.InitializeAsync(ct)`; if `this.Selection.HasServer` fall through to `StartForSelectedServerAsync` (remembered choice); otherwise set `_stateBeforeChoosing = AdminState.SignedOut`, `State = AdminState.ChoosingServer`, `RaiseChanged()` and return (never `ConfigurationError`, never connect). Add `public bool CanCancelChooseServer => this.Selection.HasServer;` and make `CancelChooseServer` a no-op when it is false. Make `UseConfiguredServerAsync` throw `InvalidOperationException` when `!Selection.HasConfiguredServer`. `ChooseServerAsync` is unchanged: on `Accepted` it already runs `RestartForNewServerAsync`, which resolves trust and proceeds to sign-in.
7. **Form** (`wasm/Nx.Web/Layout/ServerChoiceForm.razor`). Render the Cancel button only when `Session.CanCancelChooseServer`; render "Use configured server" only when `Session.Selection.HasConfiguredServer && !Session.Selection.IsConfiguredServer`; render the "current server" line only when `Session.Selection.HasServer`. Reuse existing resource keys; add no strings (shared `.resx` files are not declared).
8. **Docs.** `docs/deploy/admin-portal.md`: in step 4 mark `ADMIN_WEBSOCKET_URL` and `ADMIN_SERVER_PUBLIC_KEY` as optional (only `ADMIN_PAGES_PROJECT` is required, `ADMIN_ORGANIZATION_SLUG` optional); rewrite the `ADMIN_WEBSOCKET_URL` paragraph: optional, default server, when unset the portal opens the choose-server screen on first visit (and remembers the choice in the browser), when set it must be `wss://host[:port][/path]`; both unset is valid but **production should still set both** (recommended: no typing step, key pinned). Update the troubleshooting bullet at `:61`: a configuration error now means a *non-empty* URL that is not `wss://` or a *non-empty* key that is not 64 hex. `wasm/Nx.Web/README.md`: update line ~34 to say the default server is optional.
9. **Tests.**
   - `ServerOptionsTests`: `Validate_EmptyOrWhitespaceUrl_IsNoDefaultServer` (theory `""`, `"   "`, key empty and valid) ; `Validate_EmptyUrlWithMalformedKey_IsInvalidPublicKey`; `Validate_MalformedNonEmptyUrl_StillInvalidUrl` (theory `"nx.example.com"`, `"https://nx.example.com/ws/"`).
   - `ServerSelectionTests`: `NoConfiguredServer_HasNoServerAndEmptyInput` (`HasServer` false, `HasConfiguredServer` false, `InputText == ""`); `NoConfiguredServer_StoredChoice_BecomesSelection` (`HasServer` true, `HostKey` equals the stored host, `IsConfiguredServer` false).
   - New `NoDefaultServerTests` (build `AdminSession` like `ChangeServerTests.Create`, empty `WebSocketUrl`): `Start_NoDefaultAndNoChoice_OpensChooseServer` (`State == ChoosingServer`, `ConfigStatus == NoDefaultServer`, factory `Created == 0`, probe never called); `Start_NoDefault_CancelDoesNothing` (`CanCancelChooseServer` false; `CancelChooseServer()` leaves `ChoosingServer`); `Start_NoDefault_ChosenServerThenProceedsToTrust` (`ChooseServerAsync("chat.example.com")` returns `Accepted`, state `ServerTrustRequired`, probe received once for `wss://chat.example.com/ws/`); `Start_NoDefaultWithRememberedChoice_SkipsChooseScreen` (store pre-set to `wss://chat.example.com/ws/`; state `ServerTrustRequired` or `SignedOut`, never `ChoosingServer`); `Start_MalformedUrl_StillConfigurationError` (`"nx.example.com"` gives `AdminState.ConfigurationError`); `UseConfiguredServer_WithoutConfigured_Throws`.
   - `PortalViewModelStructureTests` (workflow structure, string assertions on the YAML): `DeployWorkflowValidatesPortalVariablesOnlyWhenSet` asserts the file contains `if [ -n "${ADMIN_WEBSOCKET_URL:-}" ]` and `if [ -n "${ADMIN_SERVER_PUBLIC_KEY:-}" ]`, still contains the 64-hex regex and the `wss://` host regex, and the output step contains `. == ""` for `WebSocketUrl`. Keep `DeployWorkflowOpensConnectSrcToWssOnly` unchanged.

## Constraints

- Skills: `admin-portal`, `identity-and-deployment`, `csharp-aot`, `testing`, `review-gates`, `do-not-do`. Do not touch CSP, `_headers`, storage rules, the service worker or any `Strings*.resx`.
- C# 14 / AOT discipline: 2-line PPN Systems Apache-2.0 header on the new file, explicit types (no `var`), `this.` on instance members where the file already does so (match the file's `_field` style in `AdminSession`/`ServerSelection`), no `Nx`/`Core`/`Admin`-prefixed new type names.
- Plausible wrong fixes: (a) returning `Valid` for an empty URL — then `GetWebSocketUri` throws on `new Uri("")`; (b) deleting the workflow checks entirely — a typo such as `ws://` or a 63-hex key must still fail the deploy; (c) leaving Cancel enabled with no server — the user lands on a screen that has no selected server.
- Never weaken or skip an existing test; do not add any file-size assertion.
- Stay strictly inside `Declared paths`; any required edit outside them (for example `docs/deploy/secrets-and-variables.md`, owned by another open PR) is a note in the PR description, not an ad-hoc change.

## Definition of done

- [ ] With `ADMIN_WEBSOCKET_URL` and `ADMIN_SERVER_PUBLIC_KEY` unset, the validation step does not report either variable and the output step passes (YAML asserts in `DeployWorkflowValidatesPortalVariablesOnlyWhenSet`); set-but-malformed values still `exit 1` via the unchanged regexes.
- [ ] `new ServerOptions { WebSocketUrl = "  " }.Validate("admin.example.com")` returns `ServerConfigStatus.NoDefaultServer`; `WebSocketUrl = "nx.example.com"` returns `InvalidUrl`; empty URL with key `"zz"` returns `InvalidPublicKey`.
- [ ] `NoDefaultServerTests.Start_NoDefaultAndNoChoice_OpensChooseServer`: `AdminSession.State == AdminState.ChoosingServer`, never `ConfigurationError`, no socket created.
- [ ] `NoDefaultServerTests.Start_NoDefault_CancelDoesNothing` and `Start_NoDefaultWithRememberedChoice_SkipsChooseScreen` pass; `Start_MalformedUrl_StillConfigurationError` passes.
- [ ] `ServerChoiceForm.razor` hides Cancel when `CanCancelChooseServer` is false.
- [ ] `docs/deploy/admin-portal.md` and `wasm/Nx.Web/README.md` state both variables are optional, what the portal does when unset, and that production should still set them.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `docs/deploy/secrets-and-variables.md` ("Required for admin portal" wording; owned by an open PR) and `scripts/gh-bootstrap-environments.sh`.
- Any CSP, `_headers`, storage, service-worker or localization-resource change; new wire packets or migrations.
- Changing the TOFU flow, the server key store, or the configured-key precedence in `ServerTrust`.
