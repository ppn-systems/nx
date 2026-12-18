# 37 — Extract `Nx.UI.Storage` and `Nx.UI.Showcase` from `Nx.UI.Core`, and stop booting into the demo

> **Type:** refactor
> **Scope:** `ui/core` split into `ui/core` + `ui/storage` + `ui/showcase`; `app/shell` + `app/desktop` startup; `shared: Nx.sln`, `**/*.slnx`, architecture tests
> **Depends on:** none. **Sequencing:** this prompt moves 26 files out of `ui/Nx.UI.Core` and edits `app/Nx.Shell`, so it MUST NOT run concurrently with any prompt that edits `ui/**` or `app/Nx.Shell/**` (prompts 32 and 35). Run it either before both start or after both are merged, then cut the branch from freshly fetched `origin/master`. Prompt 34 (mobile heads) owns `app/Nx.Android/**` and `app/Nx.iOS/**` and also edits `Nx.sln` and `app/Nx.Mobile.slnx`: this prompt does not touch the two mobile `.csproj` files (see Finding 14), and the executor rebases on `origin/master` after 34 merges and re-applies the `Nx.sln` / `app/Nx.Mobile.slnx` edits on top.
> **Branch:** `refactor/37-extract-ui-storage-and-showcase-from-ui-core`
> **Declared paths:**
> - `ui/Nx.UI.Core/**` (files leave; `Nx.UI.Core.csproj`; `Models/UserPreferences.cs`; using directives)
> - `ui/Nx.UI.Storage/**` (new project)
> - `ui/Nx.UI.Showcase/**` (new project)
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.ViewModels/Settings/SettingsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`
> - `ui/Nx.UI.ViewModels/Onboarding/ChooseServerViewModel.cs`
> - `ui/Nx.UI.Components/Views/ChooseServerView.axaml`
> - `app/Nx.Shell/Nx.Shell.csproj`
> - `app/Nx.Shell/ShellApplication.cs`
> - `app/Nx.Shell/Platform/ShowcaseHost.cs` (new)
> - `app/Nx.Shell/Platform/DesktopScopeKeyStore.cs`, `app/Nx.Shell/Services/ServerConnectionGateway.cs`, `app/Nx.Shell/Services/SidecarStorageHttpClient.cs`, `app/Nx.Shell/Services/SocketWorkspaceSession.cs`, `app/Nx.Shell/Services/SocketWorkspaceSession.LocalCache.cs`, `app/Nx.Shell/Services/SocketWorkspaceSession.Omnichannel.cs`, `app/Nx.Shell/Services/WorkspaceModelMapper.cs` (using directives only)
> - `app/Nx.Desktop/Nx.Desktop.csproj`, `app/Nx.Desktop/Program.cs`
> - `tests/app/Nx.UI.Tests/**`
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `Nx.sln`, `ui/Nx.UI.slnx`, `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, `tests/Nx.Tests.slnx`
> - `AGENTS.md`, `.agents/skills/avalonia-client/SKILL.md`, `.agents/skills/avalonia-client/reference/solution-layout-and-mvvm.md`
> - `docs/execution/37-extract-ui-storage-and-showcase-from-ui-core.md`

## Context

The owner complained that everything is "dumped into Core" and approved a refactor in waves; this is wave 1, client side. `ui/Nx.UI.Core` holds 10,062 lines of C#, of which only about 3,300 are the real kernel (interfaces, models, text helpers): the rest is a 3,087-line demo backend, test fakes, the SQLite store and the file caches. Worse, the shipped app starts inside that demo: `ShellApplication` attaches a `ShowcaseWorkspaceSession` at startup on every platform, so a user sees sample data before ever choosing a server. This prompt moves the storage implementations to a new `ui/Nx.UI.Storage` project and the demo backend plus fakes to a new `ui/Nx.UI.Showcase` project, and makes the real flow (choose server → TOFU → sign in) the default startup, with the demo reachable only through an explicit desktop command-line switch. It is a behaviour-preserving move apart from that startup fix. `AGENTS.md` layering stays: `Nx.UI.Core` → `Nx.UI.ViewModels` → `Nx.UI.Components` → `Nx.Shell` → heads.

## Findings

All facts below were read from `origin/master` at authoring time (`git show origin/master:<path>`). Nothing was compiled or run.

1. Verified: `ui/Nx.UI.Core` has 108 files besides the `.csproj`: 106 `.cs` files (10,062 lines) and two `.resx` files (3,706 lines). Per folder: `Abstractions` 919, `Models` 1,187, `Text` 1,019, `Localization` 1,459, `LocalStore` 1,259, `Services` 3,121, `Storage` 536, `Platform` 313, `Preferences` 77, `Trust` 172.
2. Verified: the startup path is `Program.Main` → `ShellApplication.OnFrameworkInitializationCompleted` — `app/Nx.Desktop/Program.cs:13`, `app/Nx.Shell/ShellApplication.cs:40`. It builds the real `ServerConnectionGateway` (line 47) and then calls `AppShellViewModel.CreateShowcaseShell(dispatcher, startInWorkspace: true, connectionGateway: gateway, …)` — `ShellApplication.cs:55-66`. Android and iOS use the same class (`app/Nx.Android/MainActivity.cs:26`), so all three heads boot into the demo.
3. Verified: `CreateShowcaseShell` with `startInWorkspace: true` runs `shell.AttachSessionAsync(new ShowcaseWorkspaceSession(time))` — `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs:210-248`. `AttachSessionAsync` sets `IsShowingChooseServer = false` (line 310). So the real flow is reached today only through "add server" (`ShowAddServer`, lines 404-408) or after signing out of the demo.
4. Verified: there is a second demo entry point in production UI: the choose-server screen has a button bound to `EnterShowcaseCommand` — `ui/Nx.UI.Components/Views/ChooseServerView.axaml:354-363`, `ui/Nx.UI.ViewModels/Onboarding/ChooseServerViewModel.cs:284-286`, wired to `AppShellViewModel.OpenShowcaseAsync` (`AppShellViewModel.cs:79`, `741-742`).
5. Verified: a shell with no workspace is an existing state: `IsShowingChooseServer` defaults to `true` (`AppShellViewModel.cs:148`), `ActiveWorkspace` is nullable (line 144), and sign-out of the last scope leaves exactly that state (lines 431, 443-456). The mobile branch uses `_shellViewModel.ActiveWorkspace?.…` (`ShellApplication.cs:99`), which is null-safe.
6. Verified: `Nx.UI.ViewModels` creates fakes as silent fallbacks in production constructors: `AppShellViewModel.cs:67-70` (`InMemoryNotificationService`, `InMemoryFilePickerService`, `InMemoryScreenCaptureService`, `InMemoryClipboardService`), `:84-85` (`InMemoryUserPreferencesStore`, `SimulatedStorageUsageService`), `ui/Nx.UI.ViewModels/Settings/SettingsViewModel.cs:69` (`InMemoryStartupRegistrationService`), `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:87` (`InMemoryFilePickerService`). `ShellApplication` already passes a real implementation for every one of them (`ShellApplication.cs:48-66`).
7. Verified: `new AppShellViewModel(` appears only inside `CreateShowcaseShell`. `CreateShowcaseShell` is called by `ShellApplication.cs:55` and 18 times in 8 files of `tests/app/Nx.UI.Tests`. `WorkspaceViewModel` is constructed 24 times in 9 test files (mostly `new(session, new SynchronousUIDispatcher(), _loc, _time)`) and once in `AppShellViewModel.cs:287`. `SettingsViewModel` is constructed in `AppShellViewModel.cs:82` and `tests/app/Nx.UI.Tests/ContactsAndStrangersTests.cs:99`. `ChooseServerViewModel` in `AppShellViewModel.cs:75` and `ChooseServerViewModelTests.cs:31`.
8. Verified: `InMemoryLocalWorkspaceStore` is not a pure fake. Production uses it as the fallback when the SQLite file cannot be opened (`app/Nx.Shell/Services/ServerConnectionGateway.cs:233-238`, `app/Nx.Shell/Services/SocketWorkspaceSession.cs:62`), it calls the `internal` `SqliteLocalWorkspaceStore.StripBytes` (`ui/Nx.UI.Core/LocalStore/InMemoryLocalWorkspaceStore.cs:279`, `SqliteLocalWorkspaceStore.cs:790`), and `ShowcaseWorkspaceSession` owns one (`ui/Nx.UI.Core/Services/ShowcaseWorkspaceSession.cs:31`). It therefore moves with the SQLite store, and `Nx.UI.Showcase` must reference `Nx.UI.Storage`.
9. Verified: two records are used by Core interfaces and must stay in Core: `StoredMessage` (`ILocalWorkspaceStore.cs`, namespace `Nx.UI.Core.LocalStore`) and `KnownHostRecord` (`IKnownHostStore.cs`, namespace `Nx.UI.Core.Trust`). `ClientStoragePaths` (53 lines, path constants only) is used by `ui/Nx.UI.Components/Services/VisualScreenCaptureService.cs:54`, so it also stays in Core. `PasswordSignInOutcome` and `ServerConnectionOutcome` are used by `IServerConnectionGateway` and stay.
10. Verified: `JsonFileUserPreferencesStore` and `JsonFileKnownHostStore` use the `internal` `AtomicJsonFileStore<T>` (`ui/Nx.UI.Core/Storage/AtomicJsonFileStore.cs:17`), so they move with it. `JsonFileUserPreferencesStore.cs:29` uses the `internal` `UserPreferencesJsonContext` declared at `ui/Nx.UI.Core/Models/UserPreferences.cs:117-119`; no other file uses that context. No `InternalsVisibleTo` exists in `ui/Nx.UI.Core`. No type under `ui/Nx.UI.Core/Models` has a non-public property or a `[JsonInclude]`/`[JsonConstructor]` attribute, so a source-generated JSON context in another assembly sees the same members.
11. Verified: only `SqliteLocalWorkspaceStore.cs` uses SQLite (`using Microsoft.Data.Sqlite;` line 12, `SQLitePCL.Batteries_V2.Init()` line 27). `Nx.UI.Core.csproj` references `Microsoft.Data.Sqlite.Core`, `SQLite3MC.PCLRaw.bundle` and `Microsoft.Extensions.Logging.Abstractions`; no file in `ui/Nx.UI.Core` uses `ILogger` or `Microsoft.Extensions.Logging`.
12. Verified: architecture rules live in `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`: the client project graph `s_allowedClientReferences` (lines 51-63), package quarantine `s_quarantinedPackages` (lines 65-79, with `Microsoft.Data.Sqlite`, `SQLitePCLRaw`, `SQLite3MC` allowed only in `Nx.UI.Core`), `ClientProjects_RespectMvvmAndHeadDag` (line 232; an unregistered client project is a violation), and `AllProductionProjects_AreDiscoveredAndNonMobileNet10ProjectsAreReferenced` (line 89; every production project except `Nx.Sidecar`, `Nx.Android`, `Nx.iOS` must be a `ProjectReference` of `Nx.Architecture.Tests.csproj`).
13. Verified: no project under `ui/` references `Nx.Socket` (`Nx.UI.Core.csproj` references contracts only; `Nx.UI.ViewModels.csproj` → Core; `Nx.UI.Components.csproj` → ViewModels), yet `ui/Nx.UI.slnx` lists `../client/Nx.Socket/Nx.Socket.csproj` in a `/socket/` folder. The entry is needless.
14. Verified: `app/Nx.Android/Nx.Android.csproj` and `app/Nx.iOS/Nx.iOS.csproj` reference only `..\Nx.Shell\Nx.Shell.csproj`. `Nx.Shell` will reference `Nx.UI.Storage`, which reaches the heads transitively, so neither mobile `.csproj` needs an edit.
15. Verified: `tests/app/Nx.UI.Tests` uses `Microsoft.Data.Sqlite` directly (`LocalStoreEncryptionTests.cs:10`, `LocalWorkspaceStoreTests.cs:11`) and gets the package transitively through its project references.
16. Verified: the rule "sign-out keeps `workspace.db` and its key" is an owner decision — `docs/execution/5-local-store-encryption-at-rest.md:20`, `app/Nx.Shell/Services/SocketWorkspaceSession.cs:508`.
17. Verified: `.github/workflows/ci.yml:73,89` builds `app/Nx.Desktop/Nx.Desktop.csproj` and tests `tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj`; both pick up the new projects through references, so CI needs no edit.
- Suspected: removing the now-unused `using Nx.UI.Core.Storage;` / `using Nx.UI.Core.Preferences;` lines is required for a clean build (unused usings as build errors). Check: the `Verification` builds fail on them if so; remove every using that no longer resolves or is no longer needed.
- Suspected: the choose-server screen renders correctly at first launch with zero workspaces. It is the same state as after the last sign-out (Finding 5), but it was not run. Check with Task 9's manual run.

## Tasks

1. **Create `ui/Nx.UI.Storage/Nx.UI.Storage.csproj`** (`Microsoft.NET.Sdk`, no extra properties; `Directory.Build.props` supplies the framework, AOT and warnings-as-errors settings). `PackageReference`: `Microsoft.Data.Sqlite.Core`, `SQLite3MC.PCLRaw.bundle`. `ProjectReference`: `..\Nx.UI.Core\Nx.UI.Core.csproj`. Remove those two `PackageReference`s from `ui/Nx.UI.Core/Nx.UI.Core.csproj`. `Directory.Packages.props` is not edited.

2. **Create `ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj`** (`Microsoft.NET.Sdk`, no packages). `ProjectReference`: `..\Nx.UI.Core\Nx.UI.Core.csproj` and `..\Nx.UI.Storage\Nx.UI.Storage.csproj` (Finding 8). It must not reference `Nx.UI.ViewModels`.

3. **Move files with `git mv`** (one commit for the moves, before any content edit, so history follows). Then change each moved file's `namespace` to the one in the table and fix `using` directives everywhere. No type, member or file is renamed.

   | Source in `ui/Nx.UI.Core/` | Lines | Destination | New namespace |
   |:--|--:|:--|:--|
   | `LocalStore/SqliteLocalWorkspaceStore.cs` | 794 | `ui/Nx.UI.Storage/LocalStore/` | `Nx.UI.Storage.LocalStore` |
   | `LocalStore/InMemoryLocalWorkspaceStore.cs` | 283 | `ui/Nx.UI.Storage/LocalStore/` | `Nx.UI.Storage.LocalStore` |
   | `LocalStore/FileScopeKeyStore.cs` | 131 | `ui/Nx.UI.Storage/LocalStore/` | `Nx.UI.Storage.LocalStore` |
   | `LocalStore/LocalStoreSchema.cs` | 22 | `ui/Nx.UI.Storage/LocalStore/` | `Nx.UI.Storage.LocalStore` |
   | `LocalStore/LocalStoreJsonContext.cs` | 17 | `ui/Nx.UI.Storage/LocalStore/` | `Nx.UI.Storage.LocalStore` |
   | `Storage/AtomicJsonFileStore.cs` | 133 | `ui/Nx.UI.Storage/` | `Nx.UI.Storage` |
   | `Storage/MediaDiskCache.cs` | 132 | `ui/Nx.UI.Storage/` | `Nx.UI.Storage` |
   | `Storage/LocalStorageUsageService.cs` | 157 | `ui/Nx.UI.Storage/` | `Nx.UI.Storage` |
   | `Preferences/JsonFileUserPreferencesStore.cs` | 43 | `ui/Nx.UI.Storage/Preferences/` | `Nx.UI.Storage.Preferences` |
   | `Trust/JsonFileKnownHostStore.cs` | 105 | `ui/Nx.UI.Storage/Trust/` | `Nx.UI.Storage.Trust` |
   | `Services/ShowcaseWorkspaceSession.cs` | 724 | `ui/Nx.UI.Showcase/` | `Nx.UI.Showcase` |
   | `Services/ShowcaseWorkspaceSession.Contacts.cs` | 403 | `ui/Nx.UI.Showcase/` | `Nx.UI.Showcase` |
   | `Services/ShowcaseWorkspaceSession.Management.cs` | 778 | `ui/Nx.UI.Showcase/` | `Nx.UI.Showcase` |
   | `Services/ShowcaseWorkspaceSession.Omnichannel.cs` | 375 | `ui/Nx.UI.Showcase/` | `Nx.UI.Showcase` |
   | `Services/ShowcaseSeedCatalog.cs` | 569 | `ui/Nx.UI.Showcase/` | `Nx.UI.Showcase` |
   | `Services/ShowcaseSampleImageFactory.cs` | 185 | `ui/Nx.UI.Showcase/` | `Nx.UI.Showcase` |
   | `Services/ShowcaseServerConnectionGateway.cs` | 53 | `ui/Nx.UI.Showcase/` | `Nx.UI.Showcase` |
   | `Platform/InMemoryClipboardService.cs` | 69 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Platform/InMemoryFilePickerService.cs` | 104 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Platform/InMemoryNotificationService.cs` | 18 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Platform/InMemoryScreenCaptureService.cs` | 35 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Platform/InMemoryStartupRegistrationService.cs` | 32 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Platform/SynchronousUIDispatcher.cs` | 20 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Preferences/InMemoryUserPreferencesStore.cs` | 34 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Storage/SimulatedStorageUsageService.cs` | 61 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `Trust/InMemoryKnownHostStore.cs` | 52 | `ui/Nx.UI.Showcase/Fakes/` | `Nx.UI.Showcase.Fakes` |
   | `LocalStore/StoredMessage.cs` | 12 | `ui/Nx.UI.Core/Models/` | `Nx.UI.Core.Models` |
   | `Trust/KnownHostRecord.cs` | 15 | `ui/Nx.UI.Core/Models/` | `Nx.UI.Core.Models` |

   Totals: 10 files / 1,817 lines to `Nx.UI.Storage`; 16 files / 3,512 lines to `Nx.UI.Showcase`; 2 files stay in Core under `Models/`. **Stay where they are, unchanged path and namespace:** `Abstractions/**`, `Models/**`, `Text/**`, `Localization/**`, `Resources/**`, `Platform/AppLocale.cs`, `Platform/ThemePreference.cs`, `Services/PasswordSignInOutcome.cs`, `Services/ServerConnectionOutcome.cs`, `Storage/ClientStoragePaths.cs` (Finding 9). After the move the folders `ui/Nx.UI.Core/LocalStore`, `Preferences` and `Trust` no longer exist, and `ui/Nx.UI.Core` holds 80 `.cs` files / 4,733 lines.

4. **`UserPreferencesJsonContext`** (Finding 10): cut the three lines `[JsonSourceGenerationOptions(WriteIndented = true)]`, `[JsonSerializable(typeof(UserPreferences))]`, `internal sealed partial class UserPreferencesJsonContext : JsonSerializerContext;` from `ui/Nx.UI.Core/Models/UserPreferences.cs` and paste them unchanged at the end of `ui/Nx.UI.Storage/Preferences/JsonFileUserPreferencesStore.cs` (the same layout `JsonFileKnownHostStore.cs` already uses for `KnownHostStoreJsonContext`). Remove the then-unused `using System.Text.Json.Serialization;` from `UserPreferences.cs` if nothing else there needs it.

5. **Remove fakes from `Nx.UI.ViewModels` constructors** (Finding 6). These are the only signature changes allowed in this prompt; parameter names do not change.
   - `SettingsViewModel`: parameter 7 becomes `IStartupRegistrationService startupService` (non-nullable, no default), add `ArgumentNullException.ThrowIfNull(startupService);`, and line 69 becomes `_startupService = startupService;`.
   - `WorkspaceViewModel`: `IFilePickerService filePickerService` becomes the 4th parameter, non-nullable, no default, directly after `LocalizationService localization`; the remaining optional parameters keep their relative order (`time`, `onBadgeCountsChanged`, `clipboardTextProvider`, `onIncomingNotificationCandidate`, `onOpenMemberProfile`, `clipboardTextWriter`, `clipboardMediaProvider`, `captureScreenRequested`, `clipboardImageWriter`). Add the null check; line 87 becomes `_filePickerService = filePickerService;`.
   - `AppShellViewModel` constructor becomes exactly:
     ```csharp
     public AppShellViewModel(
         IUIDispatcher dispatcher,
         IServerConnectionGateway connectionGateway,
         LocalizationService localization,
         IUserPreferencesStore preferencesStore,
         IStorageUsageService storageService,
         IStartupRegistrationService startupService,
         INotificationService notificationService,
         IScreenCaptureService screenCaptureService,
         IClipboardService clipboardService,
         IFilePickerService filePickerService,
         TimeProvider? time = null,
         TimeSpan? idleLockTimeout = null,
         Func<IWorkspaceSession>? showcaseSessionFactory = null)
     ```
     Null-check the seven services, assign them directly (no `?? new …`), pass them on to `SettingsViewModel` and (in `AttachSessionAsync`, line 287) to `WorkspaceViewModel` in the new parameter order.
   - Delete the static method `AppShellViewModel.CreateShowcaseShell` (lines 205-248). Store `showcaseSessionFactory` in a field; `OpenShowcaseAsync` becomes `_showcaseSessionFactory is null ? Task.CompletedTask : this.AttachSessionAsync(_showcaseSessionFactory())`; pass `showcaseSessionFactory is null ? null : this.OpenShowcaseAsync` to `ChooseServerViewModel`.
   - `ChooseServerViewModel`: parameter 4 becomes `Func<Task>? onShowcaseRequested` (same position, no null check); add `public bool IsShowcaseAvailable => _onShowcaseRequested is not null;` with an XML summary; `EnterShowcaseAsync` returns `_onShowcaseRequested?.Invoke() ?? Task.CompletedTask`.
   - After this, `ui/Nx.UI.ViewModels` contains no `InMemory…`, `Simulated…` or `Showcase…Session/Gateway` type name and its `.csproj` is unchanged (references `Nx.UI.Core` only).

6. **`ChooseServerView.axaml`** lines 352-363: add `IsVisible="{Binding IsShowcaseAvailable}"` to the demo `Button` and to the 1-pixel separator `Border` directly above it. Nothing else in the view changes; the `ShowcaseButtonLabel` string stays.

7. **Startup fix — the showcase opt-in.** Mechanism: a `--showcase` command-line switch, desktop head only. No environment variable, no build flag, nothing on mobile.
   - New `app/Nx.Shell/Platform/ShowcaseHost.cs`, modelled on `app/Nx.Shell/Push/PushRegistrationHost.cs`:
     ```csharp
     /// <summary>Process-wide hook a desktop head sets before the shell starts to opt in to the offline demo workspace.</summary>
     public static class ShowcaseHost
     {
         /// <summary>Creates the demo session; <see langword="null"/> (the default) means the demo is not available.</summary>
         public static Func<IWorkspaceSession>? SessionFactory { get; set; }
     }
     ```
   - `app/Nx.Shell/ShellApplication.cs` lines 55-66: replace the `CreateShowcaseShell` call with `new AppShellViewModel(dispatcher, gateway, localization, preferencesStore, storageService, startupService, notificationService, screenCaptureService, clipboardService, filePickerService, showcaseSessionFactory: ShowcaseHost.SessionFactory)`, immediately followed by `if (ShowcaseHost.SessionFactory is { } createShowcase) { _ = _shellViewModel.AttachSessionAsync(createShowcase()); }` (before the `PropertyChanged +=` line, as today). With the factory unset the shell starts on the choose-server screen with `ActiveWorkspace == null`.
   - `app/Nx.Desktop/Program.cs`: `Main` becomes a block body that, when `Array.IndexOf(args, "--showcase") >= 0`, sets `ShowcaseHost.SessionFactory = static () => new ShowcaseWorkspaceSession();` and then starts the app as today. Add `<ProjectReference Include="..\..\ui\Nx.UI.Showcase\Nx.UI.Showcase.csproj" />` to `app/Nx.Desktop/Nx.Desktop.csproj`. This file is the single composition point for the demo.
   - `app/Nx.Shell/Nx.Shell.csproj`: add `..\..\ui\Nx.UI.Storage\Nx.UI.Storage.csproj`. Do **not** add `Nx.UI.Showcase` to `Nx.Shell`, `Nx.Android` or `Nx.iOS`; the demo code is therefore absent from the mobile apps.
   - Fix the `using` directives in the seven `app/Nx.Shell` files listed in `Declared paths` (`Nx.UI.Core.LocalStore` → `Nx.UI.Storage.LocalStore` and/or `Nx.UI.Core.Models`; `Nx.UI.Core.Trust` → `Nx.UI.Storage.Trust` and/or `Nx.UI.Core.Models`; `Nx.UI.Core.Preferences` → `Nx.UI.Storage.Preferences`; add `using Nx.UI.Storage;` where `MediaDiskCache` / `LocalStorageUsageService` are used; keep `using Nx.UI.Core.Storage;` where `ClientStoragePaths` is used). No statement in those files changes.

8. **Tests stay in `tests/app/Nx.UI.Tests`** (no new test project). Add `ProjectReference`s to `Nx.UI.Storage` and `Nx.UI.Showcase` in `Nx.UI.Tests.csproj`.
   - New `tests/app/Nx.UI.Tests/ShowcaseShellFactory.cs`: `internal static class ShowcaseShellFactory` with `public static AppShellViewModel Create(…)` taking the same parameters, in the same order with the same defaults, as the deleted `CreateShowcaseShell`. Body: build `AppShellViewModel` with `connectionGateway ?? new ShowcaseServerConnectionGateway()`, `localization ?? new()`, and for each of the seven services the same fallback the constructor used (`new InMemoryUserPreferencesStore()`, `new SimulatedStorageUsageService(time)`, `new InMemoryStartupRegistrationService()`, `new InMemoryNotificationService()`, `new InMemoryScreenCaptureService()`, `new InMemoryClipboardService()`, `new InMemoryFilePickerService()`), `showcaseSessionFactory: () => new ShowcaseWorkspaceSession(time)`; then, when `startInWorkspace`, `_ = shell.AttachSessionAsync(new ShowcaseWorkspaceSession(time));`. Carry over the `CA2000` suppression with its justification.
   - Replace all 18 `AppShellViewModel.CreateShowcaseShell(` calls with `ShowcaseShellFactory.Create(`. Insert `new InMemoryFilePickerService()` as the 4th argument of every `WorkspaceViewModel` construction that does not already pass a file picker (where one is passed by name or position, move it to the 4th position). Add `new InMemoryStartupRegistrationService()` as the 7th argument at `ContactsAndStrangersTests.cs:99`. Update `using` directives. No assertion changes in any existing test.
   - New `tests/app/Nx.UI.Tests/ShellStartupTests.cs`:
     - `NewShell_WithoutShowcaseFactory_StartsOnChooseServerWithNoWorkspace` — construct `AppShellViewModel` directly without `showcaseSessionFactory`; assert `IsShowingChooseServer == true`, `ActiveWorkspace == null`, `Servers.Count == 0`.
     - `NewShell_WithoutShowcaseFactory_EnterShowcaseIsUnavailableAndDoesNothing` — assert `ChooseServer.IsShowcaseAvailable == false`; after `ChooseServer.EnterShowcaseCommand.ExecuteAsync(null)`, `ActiveWorkspace == null`.
     - `NewShell_WithShowcaseFactory_EnterShowcaseAttachesWorkspace` — assert `ChooseServer.IsShowcaseAvailable == true`; after the command, `ActiveWorkspace != null` and `IsShowingChooseServer == false`.
     - `ShowcaseHost_SessionFactory_DefaultsToNull` — `Assert.Null(Nx.Shell.Platform.ShowcaseHost.SessionFactory)`.

9. **Manual run** (paste the result in the PR body; if the environment has no display, say so and do not claim it): `dotnet run --project app/Nx.Desktop/Nx.Desktop.csproj -c Release` opens on the choose-server screen with no demo button; the same command with `-- --showcase` opens inside the demo workspace as before.

10. **Solutions:**
    - `Nx.sln`: add both projects nested under the existing `ui` solution folder (`{FA674B5A-3394-926C-2B1E-70E5B00E4A5C}`) with the same six configuration rows the other projects have — e.g. `dotnet sln Nx.sln add --solution-folder ui ui/Nx.UI.Storage/Nx.UI.Storage.csproj ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj`, then check the diff adds nothing else.
    - `ui/Nx.UI.slnx`: add `Nx.UI.Showcase/Nx.UI.Showcase.csproj` and `Nx.UI.Storage/Nx.UI.Storage.csproj`; delete the whole `<Folder Name="/socket/">` element (Finding 13).
    - `app/Nx.Desktop.slnx` and `tests/Nx.Tests.slnx`: add both projects to the `/ui/` folder.
    - `app/Nx.Mobile.slnx`: add `../ui/Nx.UI.Storage/Nx.UI.Storage.csproj` only.

11. **Architecture tests** (`tests/architecture/Nx.Architecture.Tests`):
    - `Nx.Architecture.Tests.csproj`: add `ProjectReference`s to both new projects (Finding 12).
    - `s_allowedClientReferences`: add `["Nx.UI.Storage"] = ["Nx.UI.Core"]` and `["Nx.UI.Showcase"] = ["Nx.UI.Core", "Nx.UI.Storage"]`; change `["Nx.Shell"]` to `["Nx.Socket", "Nx.UI.Core", "Nx.UI.Storage", "Nx.UI.ViewModels", "Nx.UI.Components"]` and `["Nx.Desktop"]` to `["Nx.Shell", "Nx.UI.Showcase"]`. `Nx.UI.Core`, `Nx.UI.ViewModels`, `Nx.UI.Components`, `Nx.Android`, `Nx.iOS` stay as they are, so the existing `ClientProjects_RespectMvvmAndHeadDag` now fails if any of them references Storage or Showcase.
    - `s_quarantinedPackages`: the three SQLite rows change from `["Nx.UI.Core"]` to `["Nx.UI.Storage"]`.
    - New fact `ShowcaseNamespace_IsNamedOnlyByDesktopEntryPoint`: enumerate `*.cs` under `client`, `ui` (excluding `ui/Nx.UI.Showcase/`) and `app`, skipping `/bin/` and `/obj/` as the license-header test does; the set of files whose text contains `Nx.UI.Showcase` must equal exactly `["app/Nx.Desktop/Program.cs"]`.
    - New fact `StorageImplementations_AreNotNamedByCoreViewModelsOrComponents`: no `*.cs` or `*.axaml` file under `ui/Nx.UI.Core`, `ui/Nx.UI.ViewModels`, `ui/Nx.UI.Components` contains `Nx.UI.Storage`, `Microsoft.Data.Sqlite` or `SQLitePCL` (note `Nx.UI.Core.Storage` does not contain the substring `Nx.UI.Storage`).

12. **Docs:** in `AGENTS.md` change `Nx.UI.{Core,ViewModels,Components}` to `Nx.UI.{Core,Storage,Showcase,ViewModels,Components}` in the Clients bullet and the Repository Layout `ui/` bullet. In `.agents/skills/avalonia-client/SKILL.md` (lines 64 and 85-86) and `reference/solution-layout-and-mvvm.md` (lines 21-22) describe the split: Core = interfaces, models, text, localization (no SQLite, no demo); Storage = SQLite local store, media/avatar disk cache, JSON file stores (only project with the SQLite package; referenced by `Nx.Shell`); Showcase = offline demo backend and in-memory fakes (referenced only by `Nx.Desktop` behind `--showcase`, and by tests). Change nothing else in those files.

## Constraints

- Pure move plus namespace rename (`avalonia-client`, `review-gates`): no logic change inside any moved file, no renamed type, member or file. The only code changes are the ones spelled out in Tasks 4-7. `git mv` every moved file.
- Sign-out never deletes local data: `workspace.db`, `db.key`, the media cache and the JSON stores are untouched by this prompt, and no delete call may be added (`avalonia-client`, prompt 5 owner decision).
- Only `ui/Nx.UI.Storage` has a `PackageReference` to SQLite. `Nx.UI.Core` references no SQLite and no Showcase; `Nx.UI.ViewModels` and `Nx.UI.Components` reference only what they reference today. `Nx.UI.Showcase` → `Nx.UI.Storage` is the one allowed cross-reference (Finding 8); do not "fix" it by copying `InMemoryLocalWorkspaceStore` or by making `StripBytes` public.
- C# 14 / Native AOT discipline (`csharp-aot`, `do-not-do`): 2-line PPN Systems Apache-2.0 header on every new file, explicit types (no `var`), `this.` on instance members, source-generated JSON only, no reflection, no type name prefixed with `Nx`, warnings as errors. New interfaces are not needed; if one appears it must live in an `*.Abstractions` namespace.
- No session persistence, auto sign-in or reconnect at startup: after this prompt a normal launch always shows the choose-server screen. That is intended; restoring the last session is a later wave.
- Plausible wrong fixes: (a) keeping `startInWorkspace: true` and hiding the demo behind `#if DEBUG` — a Debug build would still boot into sample data and the demo code would still ship in `Nx.Shell`; (b) referencing `Nx.UI.Showcase` from `Nx.Shell` or `Nx.UI.ViewModels` to keep `CreateShowcaseShell` or the `?? new InMemory…()` fallbacks — that is the dependency this prompt removes; (c) adding `InternalsVisibleTo` to `Nx.UI.Core` instead of moving `UserPreferencesJsonContext`; (d) moving `ClientStoragePaths`, `StoredMessage` or `KnownHostRecord` out of Core, which would force Core/Components to reference Storage.
- Stay strictly inside `Declared paths`; any required edit outside them (including `app/Nx.Android/**`, `app/Nx.iOS/**`, `Directory.Packages.props`, `.github/workflows/ci.yml`) is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ui/Nx.UI.Core` contains no folder `LocalStore`, `Preferences` or `Trust`, no file named `Showcase*`, `InMemory*`, `Simulated*`, `Sqlite*`, `SynchronousUIDispatcher.cs`, and its `.csproj` has no `Microsoft.Data.Sqlite.Core` or `SQLite3MC.PCLRaw.bundle` reference.
- [ ] `git log --follow` on `ui/Nx.UI.Storage/LocalStore/SqliteLocalWorkspaceStore.cs` and `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.cs` shows commits from before this branch (history kept).
- [ ] `git grep -n "CreateShowcaseShell"` returns nothing outside `docs/`; `git grep -nE "InMemory|Simulated|Nx\.UI\.Showcase" -- ui/Nx.UI.ViewModels ui/Nx.UI.Components app/Nx.Shell` returns only `InMemoryPushDeviceIdStore` in `app/Nx.Shell/Push/PushDeviceIdStore.cs` and `InMemoryLocalWorkspaceStore` in `app/Nx.Shell/Services/ServerConnectionGateway.cs` and `SocketWorkspaceSession.cs`.
- [ ] `app/Nx.Shell/ShellApplication.cs` attaches a session at startup only inside `if (ShowcaseHost.SessionFactory is { } …)`; `app/Nx.Desktop/Program.cs` is the only production file that names `Nx.UI.Showcase` and sets the factory only when `args` contains `--showcase`; `app/Nx.Android/**` and `app/Nx.iOS/**` have no diff.
- [ ] Tests `ShellStartupTests.NewShell_WithoutShowcaseFactory_StartsOnChooseServerWithNoWorkspace`, `…_EnterShowcaseIsUnavailableAndDoesNothing`, `NewShell_WithShowcaseFactory_EnterShowcaseAttachesWorkspace` and `ShowcaseHost_SessionFactory_DefaultsToNull` pass.
- [ ] Architecture tests `ClientProjects_RespectMvvmAndHeadDag`, `PackageReferences_StayQuarantinedAndBanForbiddenPackages`, `AllProductionProjects_AreDiscoveredAndNonMobileNet10ProjectsAreReferenced`, `ShowcaseNamespace_IsNamedOnlyByDesktopEntryPoint` and `StorageImplementations_AreNotNamedByCoreViewModelsOrComponents` pass.
- [ ] Every test that existed in `tests/app/Nx.UI.Tests` before this branch still exists with unchanged assertions and passes (same test count plus the four new ones).
- [ ] `ui/Nx.UI.slnx` has no `Nx.Socket` entry; `Nx.sln`, `ui/Nx.UI.slnx`, `app/Nx.Desktop.slnx`, `tests/Nx.Tests.slnx` list both new projects and `app/Nx.Mobile.slnx` lists `Nx.UI.Storage`.
- [ ] The PR body reports the Task 9 manual run (or states that no display was available).
- [ ] All `Verification` build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build ui/Nx.UI.Storage/Nx.UI.Storage.csproj -c Release
dotnet build ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj -c Release
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
git grep -n "CreateShowcaseShell" -- ui app tests
git diff --stat origin/master -- app/Nx.Android app/Nx.iOS Directory.Packages.props
```

## Out of scope

- Extracting localization (`ui/Nx.UI.Core/Localization`, `Resources`, 1,459 + 3,706 lines) into its own project — a possible later wave; it stays in `Nx.UI.Core`.
- Session persistence, remembered sign-in, auto-reconnect at startup, or any "last server" restore.
- Removing the `ShowcaseButtonLabel` resource, the unused `Microsoft.Extensions.Logging.Abstractions` reference in `Nx.UI.Core.csproj`, or `InMemoryPushDeviceIdStore` in `app/Nx.Shell`.
- Moving `ClientStoragePaths`, `PasswordSignInOutcome`, `ServerConnectionOutcome`, `AppLocale` or `ThemePreference`; any tidy-up of the remaining Core folders.
- Any change to `app/Nx.Android`, `app/Nx.iOS`, `client/Nx.Socket`, `server/`, `contracts/`, `wasm/`, CI workflows or package versions.
- Splitting `tests/app/Nx.UI.Tests` into per-project test projects.
