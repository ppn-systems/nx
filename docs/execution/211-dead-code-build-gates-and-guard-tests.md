# 211 — Pin dead-code analyzers as build errors and add a dead-declaration architecture guard

> **Type:** chore
> **Scope:** `shared: build/analyzer configuration` + `tests/architecture` (+ one dead member in `server/domain`)
> **Depends on:** none
> **Declared paths:**
> - `.editorconfig`
> - `server/Nx.Domain/Chat/ChatDomainPolicy.cs`
> - `tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/DeadDeclarationScanner.cs`

## Context

The owner wants dead code to fail the build or tests automatically, and every deletion locked by a test. Investigation shows the compiler-side rules are already enforced indirectly (see Findings), but only implicitly: one stray `dotnet_diagnostic.IDE00xx.severity = none` line, or a new `#pragma`/`NoWarn`, would silently turn them off and nothing would notice. The gaps are (1) no explicit pin plus a test that the pin and the global switches stay, (2) no guard against suppressing these rules, and (3) the analyzers cannot see unreferenced public/internal types and methods (CA1812 only catches never-instantiated internal classes). This prompt pins the six rules at `error`, guards the suppression surface, adds a text-based unreferenced-declaration scanner (tests may use plain text and reflection; AOT is irrelevant), and deletes the one dead member the scanner proves exists. No file-size or line-count limits are introduced (owner rejected those).

## Findings

- Verified: `Directory.Build.props` sets `TreatWarningsAsErrors=true`, `EnforceCodeStyleInBuild=true`, `AnalysisLevel=latest-recommended`, `GenerateDocumentationFile=true` (needed for IDE0005 in build) — `Directory.Build.props:9-13`, `:45`. `contracts/Directory.Build.props` and `tests/Directory.Build.props` import it; tests only add `NoWarn CS1591` (`tests/Directory.Build.props:8`); `tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj:5` adds `CA2000;CA1861` only.
- Verified: `.editorconfig` sets `dotnet_analyzer_diagnostic.severity = warning` globally (`.editorconfig:250` and again `:347`), `dotnet_code_quality_unused_parameters = all` (IDE0060 applies to public members too), and the Performance category (CA1812, CA1823) to warning. Combined with `TreatWarningsAsErrors`, IDE0051, IDE0052, IDE0060, IDE0005, CA1812 and CA1823 are therefore already build errors. No override of any of the six exists (`grep` of `.editorconfig`, all `*.props`, `*.csproj`: only `IDE0301/IDE0001/IDE0032/IDE0290/IDE0028/IDE0078` are relaxed, `.editorconfig:372-377`).
- Verified: the only suppression of these rules in the tree is `app/Nx.Shell/Platform/Protection/LibsecretNative.cs:28-30` (`#pragma warning disable IDE0051, CA1823 // Required by InlineArray.` around `_element0` of an `[InlineArray(32)]` struct) — legitimate and justified. There is no `GlobalSuppressions.cs`.
- Verified: a text scan (declared type/method names appearing exactly once in all `.cs/.axaml/.razor/.csproj/.json`, including tests) finds exactly one genuinely dead production member: `ChatDomainPolicy.IsWithinAuthorRecallWindow` at `server/Nx.Domain/Chat/ChatDomainPolicy.cs:72-74` (no other reference anywhere; `AuthorRecallWindow` itself is used at `server/Nx.Application/Chat/RoomMessageActionService.cs:139` and must stay).
- Verified false positives the scanner must allow-list or handle: attribute-routed handlers (`[PacketOpcode]`, e.g. `server/Nx.Handlers/Protocol/WireHelloHandlers.cs:36-41`, all `Handle*Async`); `[RelayCommand]` methods referenced only as `<Name>Command` (e.g. `UnlockWorkspace` `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs:553-555`, `OpenOverseeRoomAsync` `ui/Nx.UI.ViewModels/Workspace/OverseeViewModel.cs:108-110`, used as `OpenOverseeRoomCommand` in `tests/app/Nx.UI.Tests/WorkspaceOverseeTests.cs:45`); extension-method containers referenced only through extension syntax (`server/Nx.Host/Retention/RetentionHostLogging.cs:13`, `server/Nx.Host/DataSubjects/DataSubjectHostLogging.cs`, `server/Nx.Application/**/*Logging.cs`, `server/Nx.Infrastructure/Persistence/DataReaderExtensions.cs`); source-generator contexts (`[JsonSerializable]`, `ui/Nx.UI.Storage/Trust/JsonFileKnownHostStore.cs:105`); Minimal-API endpoint containers called via `app.MapXxxEndpoints()` (`satellites/Nx.Sidecar/Endpoints/PresignEndpoints.cs:20`); JSON DTO properties/records (`GraphAttachmentPayload`, `MessengerWebhookParty`, `IsReusable`, `MessagingType`); Objective-C/Android platform entry points (`app/Nx.iOS/AppDelegate.cs:25-34`, `app/Nx.Android/MainActivity.cs`, `Application.cs`); Avalonia `IValueConverter.ConvertBack`; WASM JS-interop callbacks (`wasm/Nx.Web/Services/BrowserSessionVault.cs`).
- Verified: tests cannot reference the architecture assembly's own files by namespace; they locate the repository via `RepositoryLayout.Root` and `RepositoryLayout.Layers` (`tests/architecture/Nx.Architecture.Tests/RepositoryLayout.cs:25,29`) and walk files with a skip list (`NamingTests.cs:15` `s_skippedDirectories`) — reuse that pattern (do not edit `NamingTests.cs`).
- Suspected: pinning the six rules explicitly at `error` is behaviour-neutral. Confirm by building (Task 5); if any build produces a new IDE0005/IDE0051/IDE0052/IDE0060/CA1812/CA1823 diagnostic, that is a blocker (the rules would then not have been active, and the violations belong in a follow-up prompt per project), not something to suppress.

## Tasks

1. `.editorconfig`: replace nothing, append directly after the existing `IDE0078` line (`:377`) a block with a comment `# Dead-code gates (guarded by DeadCodeGuardTests)` and exactly these lines: `dotnet_diagnostic.IDE0005.severity = error`, `dotnet_diagnostic.IDE0051.severity = error`, `dotnet_diagnostic.IDE0052.severity = error`, `dotnet_diagnostic.IDE0060.severity = error`, `dotnet_diagnostic.CA1812.severity = error`, `dotnet_diagnostic.CA1823.severity = error`.
2. `server/Nx.Domain/Chat/ChatDomainPolicy.cs`: delete `IsWithinAuthorRecallWindow` and its XML doc (`:72-74`). Keep `AuthorRecallWindow` (`:70`).
3. Create `tests/architecture/Nx.Architecture.Tests/DeadDeclarationScanner.cs` (internal static class, 2-line header, explicit types, no `var`): `static IReadOnlyList<string> FindUnreferenced(IEnumerable<(string Path, string Text)> sources, IReadOnlySet<string> productionPaths, IReadOnlyDictionary<string,string> allowList)` returning `path: Name` strings. Algorithm: (a) build a word-frequency map (`\b[A-Za-z_]\w*\b`) over all `sources` (production + tests + `.axaml/.razor/.xaml`); (b) in each production `.cs` file collect declared names: type declarations (`class|record|struct|interface|enum`, any accessibility `public|internal`) and `public|internal` method declarations (skip lines containing `override`, skip interface members, skip `[GeneratedRegex]`/`[LoggerMessage]`-attributed partials); (c) a name is unreferenced when its total count is 1 (the declaration itself) AND `Name + "Command"` and, when the name ends in `Async`, `Name[..^5] + "Command"` also have count 0; (d) skip a declaration when it carries an attribute whose name is in `{PacketOpcode, JsonSerializable, Export}` (look back up to 8 preceding lines), is a static class containing `this ` parameters, or is in `allowList` (key = `relative/path.cs:Name`, value = mandatory non-empty reason).
4. Create `tests/architecture/Nx.Architecture.Tests/DeadCodeGuardTests.cs` (sealed class, xunit) with these tests:
   - `DeadCodeAnalyzers_ArePinnedAsErrorInEditorConfig`: parses `.editorconfig` at `RepositoryLayout.Root`; asserts `dotnet_diagnostic.<ID>.severity = error` for each of IDE0005, IDE0051, IDE0052, IDE0060, CA1812, CA1823 and `dotnet_code_quality_unused_parameters = all`.
   - `BuildConfiguration_TreatsWarningsAsErrorsAndEnforcesCodeStyle`: parses root `Directory.Build.props` (XDocument): `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild`, `GenerateDocumentationFile` all `true`; `.editorconfig` still contains `dotnet_analyzer_diagnostic.severity = warning`.
   - `DeadCodeRules_AreNeverSuppressed`: walks every `*.cs`, `*.csproj`, `*.props`, `*.targets`, `.editorconfig`, `*.globalconfig`, `GlobalSuppressions.cs` (skip dirs as `NamingTests.s_skippedDirectories`) and fails on any line containing one of the six IDs in a `#pragma warning disable`, `SuppressMessage`, `<NoWarn>`, `WarningsNotAsErrors`, or a `dotnet_diagnostic.<ID>.severity` other than `= error`. Exact allow-list: `app/Nx.Shell/Platform/Protection/LibsecretNative.cs` (reason: InlineArray element is read by the runtime layout, not by code) and this test file (it names the IDs).
   - `NoProductionDeclaration_IsUnreferencedAnywhere`: feeds the scanner all repository sources; production paths = files under `RepositoryLayout.Layers`; asserts an empty result. Allow-list entries only for false positives that the scanner's generic skips (task 3d) do not already cover and that Finding lists (e.g. `ConvertBack`, the iOS/Android entry points, `BrowserSessionVault` JS callbacks, Sidecar `Map*Endpoints` containers, `DataReaderExtensions`, `*Logging` containers, JSON DTO records `GraphAttachmentPayload`, `MessengerWebhookParty`, `MessengerWebhookReplyTo`, `MessengerWebhookAttachmentPayload`, `ZaloMediaKind`, `RemovedScope`, `SecretSchema*`, `StorageListener`, `RestoreAttempt`, `UserPreferencesJsonContext`, `KnownHostStoreJsonContext`) — run the test, then add one entry with a one-line reason per name the test actually reports that is a verified false positive. Any other reported name is real dead code: delete it (and only it) instead of allow-listing; if the file is outside Declared paths, stop and open a blocker issue listing the names.
   - `Scanner_FlagsUnreferencedMethod_AndHonoursCommandAndAllowList` (unit test of `DeadDeclarationScanner` on synthetic sources): a class with `public static bool Unused()` and no other reference is reported; the same method referenced from a second file is not; `[RelayCommand] public Task DoAsync()` referenced as `DoCommand` is not; an allow-listed entry is not; an allow-list entry with an empty reason throws `ArgumentException`. This proves the guard is not vacuous.
   - `ChatDomainPolicy_DoesNotExposeUnusedRecallHelper`: reflection on `typeof(Nx.Domain.Chat.ChatDomainPolicy)` asserts `GetMethod("IsWithinAuthorRecallWindow")` is `null` and the public static field `AuthorRecallWindow` is still `TimeSpan.FromHours(24)` (lock for the deletion).
5. Run Verification. If building a project that was clean before now reports any of the six diagnostics, do not suppress or relax: record the file list in a blocker issue and stop.

## Constraints

- `do-not-do`, `review-gates`, `testing`, `csharp-aot`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, no `Nx`-prefixed type names. The scanner is test-only; it must not be referenced from production code.
- Plausible wrong fix: suppressing or `none`-ing a rule, widening the allow-list to make the scanner pass, or deleting the scanner's skip rules. Every allow-list entry needs a concrete reason; real dead code is deleted, not allow-listed.
- Do not add any file line-count or size pin/cap (owner decision; structural tests only). Do not edit `WorkspaceViewModel*` or `SocketWorkspaceSession*`, do not edit wire contracts, migrations or manifests (none are touched).
- Do not change `Directory.Build.props` or `Directory.Packages.props` (no package or property change is needed; the test only reads them).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Do not touch any file owned by an open PR.

## Definition of done

- [ ] `.editorconfig` contains `dotnet_diagnostic.<ID>.severity = error` for IDE0005, IDE0051, IDE0052, IDE0060, CA1812, CA1823; `DeadCodeGuardTests.DeadCodeAnalyzers_ArePinnedAsErrorInEditorConfig` passes.
- [ ] `ChatDomainPolicy.IsWithinAuthorRecallWindow` no longer exists; `DeadCodeGuardTests.ChatDomainPolicy_DoesNotExposeUnusedRecallHelper` passes and `AuthorRecallWindow` still equals 24 hours.
- [ ] `DeadCodeGuardTests.DeadCodeRules_AreNeverSuppressed` passes with exactly one allow-listed source (`LibsecretNative.cs`).
- [ ] `DeadCodeGuardTests.NoProductionDeclaration_IsUnreferencedAnywhere` passes; every allow-list entry has a non-empty reason; `Scanner_FlagsUnreferencedMethod_AndHonoursCommandAndAllowList` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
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
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~RoomMessageActionService"
```

## Out of scope

- Per-project cleanup of any new analyzer findings (follow-up prompts per project if Task 5 surfaces any), removing unused NuGet packages or project references, unused `.resx` keys, unused SQL, dead AXAML resources, unused public DTO properties.
- Unused-public-member analysis beyond methods and types (properties/fields are DTO-heavy and generator-read), and any line-count or size budget.
- Enabling further analyzers (IDE0079 unused suppression, CA1801, IDE0035) — separate decision.
