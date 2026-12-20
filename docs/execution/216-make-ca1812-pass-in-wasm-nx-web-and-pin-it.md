# 216 — Make CA1812 pass in wasm/Nx.Web without suppression and pin it as an error

> **Type:** chore
> **Scope:** `wasm/Nx.Web` (composition root + 5 types) + `.editorconfig` + `tests/architecture`
> **Depends on:** 211 (PR #291). Execute only after #291 has merged: it creates the `.editorconfig` dead-code block and `DeadCodeGuardTests.cs`, which this prompt extends. If `tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs` does not exist on `origin/master`, stop and open a blocker issue.
> **Declared paths:**
> - `.editorconfig`
> - `tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/WebCompositionStructureTests.cs`
> - `wasm/Nx.Web/Program.cs`
> - `wasm/Nx.Web/Services/ToastService.cs`
> - `wasm/Nx.Web/Services/BrowserCrossTabLock.cs`
> - `wasm/Nx.Web/Services/UpdateBridge.cs`
> - `wasm/Nx.Web/Services/SocketSessionFactory.cs`
> - `wasm/Nx.Web/Strings.cs`

## Context

Prompt 211 pins five dead-code rules at `error` but had to leave CA1812 (internal class that is never instantiated) unpinned, because `dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release` with `dotnet_diagnostic.CA1812.severity = error` fails with five errors (issue #290; coordinator approved the follow-up). All five types are used, but only through paths the analyzer cannot see: generic DI registration (`AddSingleton<T>()` / `AddSingleton<TService, TImpl>()` has no `new()` constraint, so no construction is visible) and a marker type used only as a generic argument. This prompt makes the construction visible with explicit factories (the same style `Program.cs:43-54` already uses for `AdminSession` and `ChannelAccountsScreen`), makes the localization marker public, then pins CA1812 and locks the design with structural tests. No suppression, no `none`, no `#pragma`.

## Findings

- Verified (#290): the five flagged sites are `wasm/Nx.Web/Services/ToastService.cs:28`, `Services/BrowserCrossTabLock.cs:15`, `Services/UpdateBridge.cs:15`, `Services/SocketSessionFactory.cs:15`, `Strings.cs:9`. No other verification project failed (`Nx.Domain`, `Nx.Application`, `Nx.Infrastructure`, `Nx.Host`, `Nx.Sidecar`, the three connectors, `Nx.UI.ViewModels`, `Nx.Shell` all built clean with the pin).
- Verified how each is used (none is dead; do not delete any):
  - `ToastService`: registered `wasm/Nx.Web/Program.cs:56` (`AddScoped<ToastService>()`, only constructor argument `TimeProvider`, `ToastService.cs:36`); consumed by `@inject ToastService Toasts` in `Components/ToastHost.razor:2`, `ChannelManagerDialog.razor:2`, `FacebookPageDialog.razor:3`, `ZaloLoginDialog.razor:4` and the pages `Members`, `Roles`, `Settings`, `Units`, `UnitMembers`, `ChannelRouting`.
  - `BrowserCrossTabLock`: `Program.cs:41` (`AddSingleton<ICrossTabLock, BrowserCrossTabLock>()`), primary constructor `(IJSRuntime js)` (`BrowserCrossTabLock.cs:15`); consumed by `AdminSession` through `ICrossTabLock` (`Program.cs:48`).
  - `UpdateBridge`: `Program.cs:55` (`AddSingleton<UpdateBridge>()`), constructor `(IJSRuntime js, AdminSession session)` (`UpdateBridge.cs:20`), resolved eagerly at `Program.cs:68`, injected into pages (`@inject UpdateBridge Updates` in `Pages/Channels.razor:5`, `Members.razor:4`, `Roles.razor:4`, `Sessions.razor:5`, `Settings.razor:4`, `Units.razor:4`, `UnitMembers.razor:4`, `ChannelRouting.razor:5`).
  - `SocketSessionFactory`: `Program.cs:42` (`AddSingleton<ISocketSessionFactory, SocketSessionFactory>()`), primary constructor `(ServerOptions server, BuildInfo build)` (`SocketSessionFactory.cs:15`); both dependencies are registered at `Program.cs:36-37`.
  - `Strings` (`Strings.cs:9`, empty `internal sealed class`): marker for `IStringLocalizer<Strings>`, injected in ~25 `.razor` files (for example `Components/ToastHost.razor:3`, `Layout/MainLayout.razor:7`); `AddLocalization(... ResourcesPath = "Resources")` at `Program.cs:39`; resources are `Resources/Strings.resx` and `Resources/Strings.en.resx`. A static class cannot be a generic type argument, so the type must stay a non-static class.
- Verified why only `wasm/Nx.Web` fails: CA1812 treats `internal` types as externally visible when the assembly has `InternalsVisibleTo`. Nearly every other production project declares one (`server/Nx.Host/Nx.Host.csproj:14`, `satellites/Nx.Sidecar/Nx.Sidecar.csproj:18`, `app/Nx.Shell/Nx.Shell.csproj:9`, `ui/Nx.UI.Storage/Nx.UI.Storage.csproj:9`, `client/Nx.Socket/Nx.Socket.csproj:4`, ...). `wasm/Nx.Web/Nx.Web.csproj` has none (only `wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj:4` does), so its internal types are fully analysed. Consequence: reasoning about other projects shows latent hits that are masked (for example `satellites/Nx.Sidecar/Program.cs:121` registers `internal sealed class MessengerWebhookProcessor` via `AddSingleton<IMessengerWebhookProcessor, MessengerWebhookProcessor>()`), but they do not fail the build today; do not touch them.
- Verified: `wasm/Nx.Web/Nx.Web.csproj:30-42` roots assembly `Nx.Web` for the trimmer (`TrimmerRootAssembly`), `TrimMode=partial`, `PublishTrimmed=true`, `RunAOTCompilation=false`. Factory lambdas replace reflection-based constructor activation (`ActivatorUtilities`) with direct `new`, which is more trim-friendly; no `[DynamicDependency]` or trimmer descriptor is needed. `ResourceManager` lookup for `IStringLocalizer<Strings>` uses the type's full name and assembly, so changing `Strings` from `internal` to `public` does not move or rename any resource.
- Verified: `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj` has a `ProjectReference` to `wasm/Nx.Web/Nx.Web.csproj`, so `typeof(Nx.Web.Strings)` is usable once it is public; `RepositoryLayout.Root` locates the repository (`RepositoryLayout.cs:25`).
- Suspected: a `public sealed class Strings` raises no new analyzer diagnostic (CA1515 "make types internal" is not enabled in this repository; the Razor-generated components are already `public`). Confirm by building (Task 6); if a new diagnostic appears for `Strings`, do not suppress: stop and open a blocker issue naming it.

## Tasks

1. `wasm/Nx.Web/Program.cs`: replace the four generic registrations with factories (keep the `_ =` discard style, order, and all other lines unchanged):
   - `AddSingleton<ICrossTabLock>(static sp => new BrowserCrossTabLock(sp.GetRequiredService<IJSRuntime>()))`
   - `AddSingleton<ISocketSessionFactory>(static sp => new SocketSessionFactory(sp.GetRequiredService<ServerOptions>(), sp.GetRequiredService<BuildInfo>()))`
   - `AddSingleton(static sp => new UpdateBridge(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<AdminSession>()))`
   - `AddScoped(static sp => new ToastService(sp.GetRequiredService<TimeProvider>()))`
   Leave `AddSingleton<ISessionVault, BrowserSessionVault>()` as is (it is not flagged). `Program.cs:68` (`GetRequiredService<UpdateBridge>()`) keeps working unchanged.
2. `wasm/Nx.Web/Strings.cs`: change `internal sealed class Strings` to `public sealed class Strings` and adjust the XML summary to say it is public only so the localizer marker is not a never-instantiated internal class. Keep it empty and keep its namespace `Nx.Web`.
3. `ToastService.cs`, `BrowserCrossTabLock.cs`, `UpdateBridge.cs`, `SocketSessionFactory.cs`: no change is expected (constructors and visibility stay). Edit one only if the Task 6 build proves it necessary; do not make any of them `public`.
4. Create `tests/architecture/Nx.Architecture.Tests/WebCompositionStructureTests.cs` (2-line header, `public sealed class WebCompositionStructureTests`, xunit, explicit types, no `var`) with:
   - `Program_ConstructsPortalServicesExplicitly`: reads `wasm/Nx.Web/Program.cs` under `RepositoryLayout.Root`; for each of `ToastService`, `BrowserCrossTabLock`, `UpdateBridge`, `SocketSessionFactory` asserts the text contains `new <Name>(` and that the regex `Add(Singleton|Scoped|Transient)<[^()]*\b<Name>\b[^()]*>\(\)` has no match (a parameterless generic registration would hide construction from CA1812 again).
   - `StringsMarker_IsPublicAndSealedWithResourcesBeside`: `typeof(Nx.Web.Strings)` is `IsPublic`, `IsSealed`, in namespace `Nx.Web`, and both `wasm/Nx.Web/Resources/Strings.resx` and `Strings.en.resx` exist.
   - `WebProject_DoesNotOpenInternalsToOtherAssemblies`: `wasm/Nx.Web/Nx.Web.csproj` (XDocument) has no `InternalsVisibleTo` element and `wasm/Nx.Web/**/*.cs` (skip `bin`, `obj`) contains no `InternalsVisibleTo` text. Assertion message: adding it would mask CA1812 for the whole project.
5. `.editorconfig` and `DeadCodeGuardTests.cs`, on top of the merged prompt-211 state: in the `# Dead-code gates (guarded by DeadCodeGuardTests)` block add `dotnet_diagnostic.CA1812.severity = error` (place it directly before the `CA1823` line); in `DeadCodeGuardTests.cs` add `"CA1812"` to the rule list `s_ruleIds` and to whatever list/assertion `DeadCodeAnalyzers_ArePinnedAsErrorInEditorConfig` iterates, so that all six rules (IDE0005, IDE0051, IDE0052, IDE0060, CA1812, CA1823) are asserted pinned and none is suppressible anywhere. Do not touch the suppression allow-list (still only `LibsecretNative.cs` plus the test file itself). If the file's shape differs from this description, adapt minimally and state it in the PR body.
6. Run Verification. If any listed project newly reports CA1812 (or any other new diagnostic), do not suppress, relax or widen: record file and line in a blocker issue and stop.

## Constraints

- `do-not-do`, `review-gates`, `csharp-aot`, `testing`, `admin-portal`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names, Blazor WASM stays trimmed IL (never Native AOT) with `TrimmerRootAssembly` untouched.
- Plausible wrong fixes, all forbidden: `#pragma warning disable CA1812`, `[SuppressMessage]`, `dotnet_diagnostic.CA1812.severity = none/suggestion`, `NoWarn`; adding `InternalsVisibleTo` to `Nx.Web` to hide the rule (Task 4 test fails on it); making the four service classes `public` just to dodge the rule; adding a throwaway `new Strings()` call; deleting any of the five types (all are in use, see Findings).
- Do not change `Nx.Web.csproj`, `Directory.Build.props`, any `.razor` file, any wire contract, migration or manifest. Do not add any file line-count or size pin/cap (owner decision). Do not edit files owned by an open PR; stay strictly inside Declared paths.
- Do not "fix" the masked internal classes in other projects (Findings); that is out of scope.

## Definition of done

- [ ] `dotnet_diagnostic.CA1812.severity = error` is in `.editorconfig` and `dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release` reports `0 Warning(s), 0 Error(s)`.
- [ ] `Program.cs` contains `new ToastService(`, `new BrowserCrossTabLock(`, `new UpdateBridge(`, `new SocketSessionFactory(` and none of the four appears in a parameterless `AddSingleton<...>()` / `AddScoped<...>()`; `WebCompositionStructureTests.Program_ConstructsPortalServicesExplicitly` passes.
- [ ] `typeof(Nx.Web.Strings).IsPublic` is `true`; `StringsMarker_IsPublicAndSealedWithResourcesBeside` and `WebProject_DoesNotOpenInternalsToOtherAssemblies` pass.
- [ ] `DeadCodeGuardTests` asserts CA1812 pinned (all six rules) and `DeadCodeRules_AreNeverSuppressed` still passes with exactly one allow-listed source (`LibsecretNative.cs`).
- [ ] `wasm/Nx.Web` and `Nx.Web.Tests` tests pass; all `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Unmasking CA1812 in projects that declare `InternalsVisibleTo` (would need a different mechanism and its own prompt), CA1515, or enabling any further analyzer.
- Any behavioural change to toasts, update bridge, cross-tab lock or session creation; any `.razor`, CSS, JS, resource-key or `Nx.Web.csproj` change.
- Browser smoke/e2e (`wasm/Nx.Web/e2e/smoke.mjs`) is unchanged and not part of this prompt.
