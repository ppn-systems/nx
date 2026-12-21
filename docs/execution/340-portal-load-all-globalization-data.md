# 340 — Fix the admin portal crash on startup when the culture is set (Blazor globalization data)

> **Type:** fix
> **Scope:** `wasm/portal-startup`, `tests/architecture`
> **Depends on:** none
> **Declared paths:**
> - `wasm/Nx.Web/Nx.Web.csproj`
> - `wasm/Nx.Web/Program.cs`
> - `tests/architecture/Nx.Architecture.Tests/WebCompositionStructureTests.cs`
> - `.agents/skills/admin-portal/SKILL.md`

## Context

The owner reports that the deployed admin portal fails at startup with this browser console error:

```
blazor.webassembly.js:1 ManagedError: AggregateException_ctor_DefaultMessage (Blazor detected a change in the application's culture that is not supported with the current project configuration. To change culture dynamically during startup, set <BlazorWebAssemblyLoadAllGlobalizationData>true</BlazorWebAssemblyLoadAllGlobalizationData> in the application's project file.)
```

`Program.Main` reads the stored language and sets `CultureInfo.DefaultThreadCurrentCulture` / `DefaultThreadCurrentUICulture` to `vi-VN` (default) or `en-US` after the host is built (`wasm/Nx.Web/Program.cs:84-87`). By default Blazor WebAssembly loads only the ICU shard that matches the browser's locale. Vietnamese is not in the shard most browsers load, so switching to `vi-VN` at startup is refused, and the app never renders. The project already opts out of invariant globalization because Vietnamese sorting and accent folding need ICU (`wasm/Nx.Web/Nx.Web.csproj:9-10`). The documented .NET fix is to load all globalization data.

## Findings

- Verified: culture switch at startup — `wasm/Nx.Web/Program.cs:84-87`.
- Verified: `<InvariantGlobalization>false</InvariantGlobalization>` and no `BlazorWebAssemblyLoadAllGlobalizationData` — `wasm/Nx.Web/Nx.Web.csproj:9-10`.
- Verified: `tests/architecture/Nx.Architecture.Tests/WebCompositionStructureTests.cs` already reads the portal project and composition source structurally; extend it rather than adding a new file.
- Verified: `.agents/skills/admin-portal/SKILL.md:95` requires `node wasm/Nx.Web/e2e/smoke.mjs` to print `SMOKE PASSED` before a portal change is reported done.

## Tasks

1. `wasm/Nx.Web/Nx.Web.csproj`: next to `InvariantGlobalization`, add `<BlazorWebAssemblyLoadAllGlobalizationData>true</BlazorWebAssemblyLoadAllGlobalizationData>` with a one-line comment: the portal switches to `vi-VN`/`en-US` at startup, which needs the full ICU data rather than the browser-locale shard. Do not change `InvariantGlobalization`, trimming, AOT or CSP.
2. `wasm/Nx.Web/Program.cs`: keep the culture logic. Only if needed for clarity, add a short comment that the switch relies on the project property above. No behaviour change.
3. `tests/architecture/Nx.Architecture.Tests/WebCompositionStructureTests.cs`: add `Portal_SwitchesCultureAtStartup_LoadsAllGlobalizationData`: if `wasm/Nx.Web/Program.cs` assigns `CultureInfo.DefaultThreadCurrentCulture` or `DefaultThreadCurrentUICulture`, then `wasm/Nx.Web/Nx.Web.csproj` must contain `<BlazorWebAssemblyLoadAllGlobalizationData>true</BlazorWebAssemblyLoadAllGlobalizationData>` and `<InvariantGlobalization>false</InvariantGlobalization>`. Assert the Program.cs condition is actually met today (non-vacuous).
4. `.agents/skills/admin-portal/SKILL.md`: one line under the build/configuration notes: the portal loads all ICU data because it switches culture at startup; removing the property crashes startup.
5. Verify in a real browser: `dotnet publish wasm/Nx.Web` (Release), serve the publish `wwwroot` with any static server, and open it in the pre-installed Chromium via Playwright with browser locale `en-US` and stored language unset (vi-VN default), then again with stored language `en`. Assert the page renders the choose-server / configuration screen and the console has no `ManagedError` and no "culture" error. Put this check in the PR body with the console output. Also run `node wasm/Nx.Web/e2e/smoke.mjs` if its prerequisites are available; if not (needs a real Nx.Host + PostgreSQL), say so in the PR body.

## Constraints

- No change to CSP, the service worker, storage, or any other project.
- No new analyzer suppressions; no line-count pins.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `BlazorWebAssemblyLoadAllGlobalizationData` is `true` in `Nx.Web.csproj`; `InvariantGlobalization` stays `false`.
- [ ] `WebCompositionStructureTests.Portal_SwitchesCultureAtStartup_LoadsAllGlobalizationData` passes and fails if the property is removed.
- [ ] A Playwright run against the published portal shows no culture `ManagedError` for both vi-VN (default) and en; evidence in the PR body.
- [ ] `tests/wasm/Nx.Web.Tests` and `tests/architecture/Nx.Architecture.Tests` pass; CI green on Linux and Windows.

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Hybrid globalization or a custom ICU shard (larger change; revisit only if download size becomes a problem).
- Redeploying production (owner decides).
