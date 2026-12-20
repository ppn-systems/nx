# 262 — Make the Avalonia headless platform start only through the shared "Headless" collection, and guard it with a structural test

> **Coordinator decisions (binding):**
> - Nx is in the dev phase; this prompt changes no production code, no wire contract, no migration. `WireProtocol.Version` stays `1`.
> - Never rebase: merge `origin/master` into the branch. Branch name: `fix/262-headless-platform-single-owner`.
> - The executor has no Docker: run only the `.csproj` commands below (neither test project needs Docker).
> - Never skip a test, never loosen an assertion, never raise a timeout. Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.
> - Do not add any per-file line-count pin or cap; enforce design structurally (owner decision, prompt 215).
> - Logout must not delete local data (not touched here).

> **Type:** test
> **Scope:** `tests/app` (Nx.UI.Tests headless-platform ownership) and `tests/architecture` (one new structural guard)
> **Depends on:** none
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/ContentProtectionTests.cs`
> - `tests/app/Nx.UI.Tests/HeadlessCollection.cs`
> - `tests/app/Nx.UI.Tests/HeadlessWorkspaceViewTests.cs`
> - `tests/app/Nx.UI.Tests/MobileZaloLayoutTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/HeadlessPlatformOwnershipStructureTests.cs`
>
> No production file is declared. `tests/app/Nx.UI.Tests/ZaloReactionPickerTests.cs` is read-only here (it is already correct, see Findings). `tests/app/Nx.UI.Tests/PhotoViewerAndScreenSnipTests.cs` and `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs` are owned by open prompts 223 and 222: do not edit them even if the new guard would flag them (it must not; if it does, that is a blocker issue naming the file and line).

## Context

`ZaloReactionPickerTests` failed once on CI job "Test (light)" with a headless-platform initialisation race on PR #347 and passed on re-run. Re-running a red leg hides real races (`testing` skill: tests are deterministic, no order dependence, no shared mutable state). Nx.UI.Tests has exactly one sanctioned way to get an Avalonia platform: the process-wide `SharedHeadlessSession` (one `HeadlessUnitTestSession`), used from classes marked `[Collection("Headless")]`, with the session torn down by `HeadlessSessionFixture` after the last "Headless" test. xUnit runs different collections in parallel, so any test class OUTSIDE that collection that touches an Avalonia static (`Dispatcher.UIThread`) races the session's start and its teardown. There is exactly one such class today. This prompt removes it and adds a structural test that fails if any UI test class starts or touches the headless platform another way.

## Findings

- Verified: `ZaloReactionPickerTests` already follows the sanctioned pattern: `[Collection("Headless")]` at `tests/app/Nx.UI.Tests/ZaloReactionPickerTests.cs:36`, and its four rendering tests enter Avalonia only via `SharedHeadlessSession.Instance.Dispatch(...)` (`:142`, `:172`, `:225`, `:279`) with windows registered through `HeadlessWindows.Track` (`:152`, `:183`, `:234`). Its other tests (`WithEntryAsync`, `:324-331`) only build a `WorkspaceViewModel` over a `SynchronousUIDispatcher` and never touch Avalonia. The class itself is therefore not the owner of the race.
- Verified: the headless platform is started in exactly one way across Nx.UI.Tests: `SharedHeadlessSession` (`tests/app/Nx.UI.Tests/MobileZaloLayoutTests.cs:356-371`) calls `HeadlessUnitTestSession.StartNew(typeof(HeadlessTestApp))` inside a `Lazy` with `ExecutionAndPublication`; `HeadlessTestApp` (with `UseSkia()` and `UseHeadless(...)`) is declared at `tests/app/Nx.UI.Tests/HeadlessWorkspaceViewTests.cs:478-490`. There is no `[AvaloniaFact]`, `[AvaloniaTheory]`, `AvaloniaTestApplication` or `Avalonia.Headless.XUnit` use anywhere in `tests/app/Nx.UI.Tests` (grep returned none), and no `xunit.runner.json` / `CollectionBehavior` override. The two owning types live in two unrelated test files instead of next to the collection definition in `tests/app/Nx.UI.Tests/HeadlessCollection.cs:14-31`.
- Verified: every class in Nx.UI.Tests that use `SharedHeadlessSession`, `HeadlessWindows` or `HeadlessUnitTestSession` carry `[Collection("Headless")]`. The only test file that has `using Avalonia...` and no `[Collection("Headless")]` is `tests/app/Nx.UI.Tests/ContentProtectionTests.cs` (`using Avalonia.Controls;` at `:9`, class at `:27`, no collection attribute).
- Verified: `ContentProtectionTests.DesktopService_WindowHandleDescriptorNotHwndOrNsWindow_DoesNotCallExclusion` (`tests/app/Nx.UI.Tests/ContentProtectionTests.cs:136-148`) builds the PUBLIC constructor `new DesktopContentProtectionService(None, exclusion)` (`:141`). That constructor wires `PostToUiThread` (`app/Nx.Shell/Platform/ContentProtection/DesktopContentProtectionService.cs:28`), and `noWindow.SetProtected(true, "cover")` (`:144`) calls it from a plain xUnit pool thread (`DesktopContentProtectionService.cs:56-64` then `:117-126`): `Dispatcher.UIThread.CheckAccess()` (`:119`) and `Dispatcher.UIThread.Post(action)` (`:125`). That is an unsynchronised touch of the Avalonia UI-thread dispatcher singleton, in a class that is not in the "Headless" collection, so it runs in parallel with the collection's session start and teardown (`HeadlessSessionFixture.Dispose`, `HeadlessCollection.cs:23-28`). Because the action is posted, not run, the `Assert.Empty(exclusion.Calls)` at `:147` is also vacuous for the `noWindow` case today.
- Suspected (confirm, then record in the PR body): this is the cause of the one-off CI failure. The author had no access to the failed CI log. Check: if `gh run view`/`gh run view --log-failed` can retrieve the failed "Test (light)" job for PR #347, paste the exception type and top stack frames into the PR body; if it shows a frame outside `Dispatcher.UIThread` or the headless session start, STOP after Task 1 and Task 2 and report it as a blocker issue instead of guessing further. If the log is not retrievable, say so in the PR body and state the verified facts above as the basis.

## Tasks

1. `tests/app/Nx.UI.Tests/HeadlessCollection.cs`: move `HeadlessTestApp` (from `HeadlessWorkspaceViewTests.cs:478-490`) and `SharedHeadlessSession` (from `MobileZaloLayoutTests.cs:351-371`, including its XML doc comment) into this file, unchanged in behaviour (same `Lazy` with `LazyThreadSafetyMode.ExecutionAndPublication`, same `HeadlessUnitTestSession.StartNew(typeof(HeadlessTestApp))`, same `DisposeIfCreated`). Add the `using` directives the moved code needs (`Avalonia`, `Avalonia.Headless`, `Avalonia.Themes.Fluent`, `Avalonia.Skia` extension namespace as currently resolved for `UseSkia()` / `WithInterFont()`). Delete the originals from the two source files and remove any `using` that becomes unused there (warnings are errors).
2. `tests/app/Nx.UI.Tests/ContentProtectionTests.cs`: add `[Collection("Headless")]` to `ContentProtectionTests` and change `DesktopService_WindowHandleDescriptorNotHwndOrNsWindow_DoesNotCallExclusion` to `public async Task` that runs its whole body inside `SharedHeadlessSession.Instance.Dispatch(() => { ...; return Task.CompletedTask; }, CancellationToken.None)` (same pattern as `ZaloReactionPickerTests.cs:172-208`), so `PostToUiThread` takes the `CheckAccess() == true` branch and runs `ApplyDesired` inline. Keep both assertions semantics: `Assert.Empty(exclusion.Calls)` must now hold because the `noWindow` and `x11` services were genuinely applied and neither reached the exclusion. Do not change any other test in the file and do not change `DesktopContentProtectionService` (production).
3. New `tests/architecture/Nx.Architecture.Tests/HeadlessPlatformOwnershipStructureTests.cs` (2-line PPN Systems Apache-2.0 header, namespace `Nx.Architecture.Tests`, `public sealed class HeadlessPlatformOwnershipStructureTests`). It scans `tests/app/Nx.UI.Tests/**/*.cs` (skip `/obj/` and `/bin/`, resolve via `RepositoryLayout.Root`, the way `NoLineBudgetTests.ScanFolder` does) and asserts all of the following, each as its own `[Fact]`, each with a failure message listing `relative/path:line`:
   - `HeadlessPlatform_IsStartedOnlyInHeadlessCollectionFile`: the substrings `HeadlessUnitTestSession.StartNew(`, `UseHeadless(`, `AppBuilder.Configure<` and `class HeadlessTestApp` / `class SharedHeadlessSession` occur only in `HeadlessCollection.cs`, and each of `class SharedHeadlessSession`, `class HeadlessTestApp`, `[CollectionDefinition("Headless")]` is declared exactly once across the folder.
   - `NoAvaloniaXunitIntegration_IsUsed`: none of `AvaloniaFact`, `AvaloniaTheory`, `AvaloniaTestApplication`, `Avalonia.Headless.XUnit` appears in the folder (these start a second, per-attribute headless session on a different thread, which is the failure `SharedHeadlessSession` documents).
   - `EveryCollectionAttribute_UsesTheHeadlessCollection`: every `[Collection(` in the folder has the literal argument `"Headless"` (no second collection, no per-class session).
   - `EveryTestFileThatTouchesAvalonia_IsInTheHeadlessCollection`: every file other than `HeadlessCollection.cs` that contains `using Avalonia` or `Dispatcher.UIThread` or `SharedHeadlessSession` or `HeadlessWindows` must have `[Collection("Headless")]` immediately before every `class` declaration that contains an `[Fact]` or `[Theory]` in that file. Implement with a regex over the file text that, for each `public sealed class X` / `public class X` containing test attributes, checks the attribute block directly above it; do not use reflection (the architecture project does not reference Nx.UI.Tests).
   - `Scanner_FlagsSyntheticOffenders` (self-test, mirrors `NoLineBudgetTests.LineBudgetScan_FlagsASyntheticOffender`): feed the rule helpers (i) a class using `Dispatcher.UIThread.Post(` with no collection attribute, (ii) a file containing `[AvaloniaFact]`, (iii) a second `HeadlessUnitTestSession.StartNew(` in a non-collection file, and (iv) a class marked `[Collection("Other")]`; assert each is reported, and assert a class marked `[Collection("Headless")]` that uses `SharedHeadlessSession` is not. Build the offending literals from concatenated pieces so this test file never matches its own patterns, and so `NoLineBudgetTests` (which scans this folder for line-count idioms) is not triggered: the new file must contain no line-count idiom.
   Assert a minimum scanned-file count (more than 40 files) so a moved folder cannot make the guard pass vacuously.
4. Run the proof-by-reversion once locally and record it in the PR body: temporarily remove `[Collection("Headless")]` from `ContentProtectionTests`, run the architecture test project, confirm `EveryTestFileThatTouchesAvalonia_IsInTheHeadlessCollection` fails naming `ContentProtectionTests.cs`; restore the attribute. Do the same once by pasting `HeadlessUnitTestSession.StartNew(` into a scratch non-collection test file and confirming `HeadlessPlatform_IsStartedOnlyInHeadlessCollectionFile` fails; delete the scratch file. Do not commit either reversion.
5. Behaviour check (determinism): run `dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --filter "FullyQualifiedName~ContentProtectionTests|FullyQualifiedName~ZaloReactionPickerTests|FullyQualifiedName~MobileZaloLayoutTests"` 20 times in a row (a shell loop) and require 20 green runs; paste the loop output into the PR body. This is evidence only; no repetition loop is added to the repo.

## Constraints

- `testing` (headless UI + determinism), `avalonia-client`, `csharp-aot` (explicit types, no `var`, `this.` on instance members, 2-line header), `do-not-do`, `review-gates`.
- Plausible wrong fixes, and why they are wrong: (a) a `[Retry]`/re-run or rerun-on-failure wrapper hides the race; (b) disabling xUnit parallelisation (`parallelizeTestCollections=false` or `[assembly: CollectionBehavior(DisableTestParallelization = true)]`) masks the cause globally and slows the whole suite (prompt 55 already rejected this); (c) adding a delay or a second `HeadlessUnitTestSession` per class (Avalonia caches styled objects on the thread of the first session, see the `SharedHeadlessSession` doc comment at `MobileZaloLayoutTests.cs:351-355`, so a second session makes renders throw "different thread owns it"); (d) switching `ZaloReactionPickerTests` to `[AvaloniaFact]`, which would start a competing session; (e) weakening the `Assert.Empty(exclusion.Calls)` in `ContentProtectionTests`, or changing `DesktopContentProtectionService`.
- The guard must be structural (forbidden constructs, required attribute, single declaration), never a size or count pin of file lines.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SharedHeadlessSession` and `HeadlessTestApp` are declared once, in `tests/app/Nx.UI.Tests/HeadlessCollection.cs`, and absent from `HeadlessWorkspaceViewTests.cs` and `MobileZaloLayoutTests.cs`; behaviour of the `Lazy`/`StartNew`/`DisposeIfCreated` code is unchanged.
- [ ] `ContentProtectionTests` is `[Collection("Headless")]`, and `DesktopService_WindowHandleDescriptorNotHwndOrNsWindow_DoesNotCallExclusion` runs inside `SharedHeadlessSession.Instance.Dispatch`; its `Assert.Empty(exclusion.Calls)` is unchanged and passes.
- [ ] `HeadlessPlatformOwnershipStructureTests.HeadlessPlatform_IsStartedOnlyInHeadlessCollectionFile`, `NoAvaloniaXunitIntegration_IsUsed`, `EveryCollectionAttribute_UsesTheHeadlessCollection`, `EveryTestFileThatTouchesAvalonia_IsInTheHeadlessCollection` and `Scanner_FlagsSyntheticOffenders` pass, and the two reversions in Task 4 each made exactly the named test fail (reported in the PR body).
- [ ] `NoLineBudgetTests` still passes (the new file contains no line-count idiom).
- [ ] The three-class loop in Task 5 is 20/20 green; the PR body states whether the PR #347 log was retrievable and, if so, quotes the exception type and top frames.
- [ ] Both `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`, and no test is skipped or weakened.

## Verification

```pwsh
# Run sequentially; never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any production change (including `DesktopContentProtectionService` or making `PostToUiThread` injectable).
- `ZaloReactionPickerTests.cs` and every other class already in the "Headless" collection; `PhotoViewerAndScreenSnipTests.cs` and `SettingsViewModelTests.cs` (open prompts 223 and 222).
- Changing xUnit parallelism, adding a retry mechanism, or adding any Avalonia.Headless.XUnit package reference.
- Auditing other test projects (`tests/wasm`, `tests/client`) for headless use.
