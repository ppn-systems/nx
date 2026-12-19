# 196 — Shrink `AppShellViewModel` further, dispose `SocketWorkspaceSession` subscriptions in reverse order, broaden the subscription-field guard and delete dead members

> **Coordinator decisions (binding):**
> - Client side only. Runs in parallel with 194 (server chat room services), 195 (wasm portal) and 186 (contracts/omnichannel packets); stay out of their files.
> - Never rebase: merge origin/master instead and re-measure every line count after each merge. Never raise a budget or limit (lowering or newly pinning at the measured size is fine); never skip a test; never write the abbreviation "Org"; no `Nx` type prefix.
> - #211 rule: no new partial on `AppShellViewModel`, `WorkspaceViewModel` or `SocketWorkspaceSession`; logic goes into collaborator classes.
> - No Docker in the executor container: leave Testcontainers suites to CI, run only the commands under Verification.

> **Type:** refactor
> **Scope:** `ui/Nx.UI.ViewModels/Shell`, `app/Nx.Shell/Services` and their architecture and session tests. Behaviour-preserving apart from the dispose order in Task 2; no wire, contract, resx, XAML or package change; public API of `AppShellViewModel`, `SocketWorkspaceSession` and `IWorkspaceSession` unchanged.
> **Depends on:** none (189 and 190 are merged: PR #261, #263).
> **Branch:** `refactor/196-client-shell-and-workspace-session-cleanup`
> **Commit read:** `origin/master` at `261c764d` or later; re-read on the merged tip.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/ShellPreferencesApplier.cs` (new; rename allowed, same folder)
> - `ui/Nx.UI.ViewModels/Shell/ProfileModalFactory.cs` (new; only if Task 1 needs it, otherwise fold into an existing collaborator)
> - `ui/Nx.UI.ViewModels/Shell/PrivacyGateCoordinator.cs`, `NotificationToastViewModel.cs`, `ScreenshotAttachmentFactory.cs`, `WorkspaceScopeRegistry.cs`, `IdleLockMonitor.cs` (only to host the extracted code or delete a dead member)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `app/Nx.Shell/Services/RoomSyncSessionService.cs`, `ChatMessageSendService.cs`, `ConversationLabelSessionService.cs`, `OmnichannelRoomSessionService.cs`, `OmnichannelPushMapper.cs` (dead-member deletion only)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.Omnichannel.cs`, `.LocalCache.cs` (dead-member deletion only)
> - `tests/architecture/Nx.Architecture.Tests/AppShellViewModelStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs`
> - `tests/app/Nx.UI.Tests/Session/SocketWorkspaceSessionContractTests.cs`
> - `tests/app/Nx.UI.Tests/Session/SessionTestDoubles.cs` (only if a harness helper is needed; expected: no edit)
> - `tests/app/Nx.UI.Tests/ShellPreferencesApplierTests.cs` (new; only if Task 1 adds logic worth a direct test)
>
> Not declared, do not edit: `wasm/**`, `server/**`, `contracts/**`, `satellites/**`, `client/**`, `WorkspaceViewModel*.cs`, `WorkspaceViewModelStructureTests.cs`, any resx or XAML, other `SocketWorkspaceSession.*.cs` partials, `TagSessionService.cs`, `ChannelContactMergeService.cs`, `ChatReactionSessionService.cs`, `AttachmentSessionService.cs`. Any other required edit is a blocker issue.

## Context

#261 split `AppShellViewModel` and pinned `FacadeLines = 783`; #263 extracted five collaborators from `SocketWorkspaceSession` and replaced 12 subscription fields by `_subscriptions`. Four small follow-ups remain.

## Findings

- Verified F1: `AppShellViewModelStructureTests.cs:19` pins `FacadeLines = 783`; `AppShellViewModel.cs` is 783 lines. It still holds `OnPreferencesChanged(UserPreferences)` (`AppShellViewModel.cs:631-663`, about 33 lines: theme sync, toast hide, remembered-account apply/clear, fan-out to `_scopes.Values` via `ApplyPreferences`, `SetAllowStrangerMessagesPreferenceAsync`) and a 20-line inline lambda that sends a friend request inside the `new ProfileModalViewModel(...)` call (`:134-158`), next to `OnOwnProfileUpdated`/`StartDirectChatFromProfileAsync`.
- Verified F2: collaborators in `ui/Nx.UI.ViewModels/Shell` are capped by `s_collaboratorLines` (`AppShellViewModelStructureTests.cs:25-31`) and may not contain `AppShellViewModel`, `Dispatcher`, `Task.Run`, `System.Reflection`, `ILogger`, `SynchronizationContext`, nor `File.`/`Directory.`/`Path.` (except `ScreenshotAttachmentFactory`). They therefore cannot take the facade; the facade passes delegates or the objects they act on (`SettingsViewModel`, `ChooseServerViewModel`, `NotificationToastViewModel`, `WorkspaceScopeRegistry`).
- Verified F3: `SocketWorkspaceSession.DisposeAsync` (`SocketWorkspaceSession.cs:260-295`) disposes `_subscriptions` with `for (int i = 0; i < _subscriptions.Count; i++)` (creation order), then `_roomList`, `Presence`, `_objectTransfer`, `_push`, lifecycle, socket, pending persist, store. The existing test `SocketWorkspaceSessionContractTests.DisposeAsync_DisposesSubscriptionsInSubscribeOrderBeforeTheSocket` (`:67-75`) asserts `SessionHarness.SubscribeOrder.Select(n => "Dispose:" + n)`; the harness logs `Subscribed(name)` and `Dispose:<name>` into one log (`SessionTestDoubles.cs:272-278`).
- Verified F4: `SocketWorkspaceSessionStructureTests.NoSubscriptionFieldsInTheFacade` (`:299-312`) uses the regex `private readonly IDisposable _\w+Sub\b` (`:372`), so it misses `IDisposable? _x`, `private IDisposable _x`, `readonly IDisposable[]`, `List<IDisposable>` other than `_subscriptions`, `IAsyncDisposable`, `CancellationTokenSource`, and fields not named `*Sub`.
- Suspected (confirm by `rg` across `app/ ui/ client/ tests/`): dead members (private/internal methods, fields, consts, ctor parameters or `using`s with no reader) in `AppShellViewModel.cs`, `SocketWorkspaceSession.cs`, `SocketWorkspaceSession.Omnichannel.cs`, `.LocalCache.cs` and the five services from #263 (`RoomSyncSessionService`, `ChatMessageSendService`, `ConversationLabelSessionService`, `OmnichannelRoomSessionService`, `OmnichannelPushMapper`). Candidates to check first: `LoadCachedRoomsAsync`/`LoadCachedMessagesAsync`/`LoadCachedMembersAsync` in `.LocalCache.cs` (callers moved into `RoomSyncSessionService`), constants and collaborator ctor parameters left unused after the move.

## Tasks

1. **Lower `FacadeLines`.** Extract `OnPreferencesChanged` into a new `ShellPreferencesApplier` (`internal sealed class`, `ui/Nx.UI.ViewModels/Shell`) taking by constructor `ChooseServerViewModel`, `NotificationToastViewModel`, `WorkspaceScopeRegistry` and delegates `Func<WorkspaceViewModel?> activeWorkspace`, `Action<ThemePreference> setTheme` (`Func`/`Action` for the theme getter/setter and the `ShowSelfOnlineStatus` change notification); `AppShellViewModel.OnPreferencesChanged` becomes a one-line call. Move the profile friend-request lambda (F1) into a named method on an existing collaborator, or `ProfileModalFactory`, so the `new ProfileModalViewModel(...)` argument list shrinks; keep every comment and the `ConfigureAwait(true)` calls. Do not add a partial. Keep `AppShellViewModel.OnPreferencesChanged` subscribed/unsubscribed exactly as today (`:126`, `:602`). Target `AppShellViewModel.cs` at most 760 lines; pin `FacadeLines` at the measured count (`'\n'` count, as `CountLines`), add each new file to `s_collaboratorLines` at its measured size (not rounded up by more than 5), and keep `s_forbiddenInCollaborators` satisfied. If the target is missed by more than 10 lines, pin the real measured number (never 783) and say why in the PR body.
2. **Reverse dispose order.** In `SocketWorkspaceSession.DisposeAsync` iterate `_subscriptions` from `Count - 1` down to `0`. The rest of the sequence (room list, presence, object transfer, push, lifecycle, socket, pending persist tail, store) stays in the same relative order, with the "Closes the connection only; the workspace.db file is kept across sign-out." comment unchanged. Update `DisposeAsync_DisposesSubscriptionsInSubscribeOrderBeforeTheSocket` (rename to `..._InReverseSubscribeOrder_...`) so the expected log is `SessionHarness.SubscribeOrder.Reverse().Select(n => "Dispose:" + n)` followed by the same socket-dispose entry it asserts today. Add `DisposeAsync_IsIdempotent_AndDisposesEachSubscriptionOnce` asserting a second `DisposeAsync` adds no further `Dispose:` log entries.
3. **Broaden the guard.** Replace `SubscriptionField()` with a regex that matches any field declaration whose type is `IDisposable`, `IAsyncDisposable`, `CancellationTokenSource`, or `IDisposable[]`/`List<IDisposable>`/`IReadOnlyList<IDisposable>`, nullable or not, with any modifiers and any name, for example `(?m)^\s*(?:(?:private|internal|protected|public|static|readonly|volatile)\s+)*(?:IDisposable|IAsyncDisposable|CancellationTokenSource|(?:List|IList|IReadOnlyList|HashSet)<IDisposable>|IDisposable\[\])\??\s+_?\w+\s*(?:[;=]|\s*$)`, tuned until the real facade passes with exactly one allowed field (`_subscriptions`, whitelisted by name in the test with a comment). Extract the scan into `internal static IReadOnlyList<string> FindDisposableFields(string source)` so it can be called on a string, and add `FindDisposableFields_FlagsEveryDisposableFieldShape` (xUnit theory over at least: `private readonly IDisposable _a;`, `private IDisposable? _b;`, `private readonly IDisposable[] _c = [];`, `private readonly List<IDisposable> _d = [];`, `private IAsyncDisposable _e;`, `private CancellationTokenSource? _f;`, `IDisposable x;` -> each returns 1 hit) and `FindDisposableFields_IgnoresLocalsParametersAndComments` (a method parameter `IDisposable d`, a local `IDisposable s = ...;` inside a method body indented deeper than a member, `// private IDisposable _x;`, and `_subscriptions` itself via the whitelist -> 0 hits). Also prove the real scan fails on a sample: `NoSubscriptionFieldsInTheFacade` must call the same helper over each `SocketWorkspaceSession*.cs`.
4. **Dead members.** For every private/internal member, constant, parameter and `using` in the files named in F-suspected, run `rg -n "<name>" app ui client tests` and delete each one with zero readers (including members only referenced by the declaration or by a test that exists solely to call it; delete that test too and list it in the PR body). Do not delete public API of `IWorkspaceSession`, `[RelayCommand]`/`[ObservableProperty]` members bound from XAML (check `rg "<Name>" --glob "*.axaml"`), or anything reached by reflection-free source generators. After deletions re-measure and lower the pinned budgets in both architecture tests (`s_partialLines` entries, `s_collaboratorLines` entries, `FacadeLines`) to the new measured sizes; lowering is expected, raising is forbidden. List each deleted member with its file in the PR body, or write "none found" per file.

## Constraints

- Skills: `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`.
- Plausible wrong fix 1: move the lines into `AppShellViewModel.Preferences.cs`. Forbidden: the `AppShellViewModel_StaysWithinMeasuredBudget` test requires exactly one file, and #211.
- Plausible wrong fix 2: pass `this` / reference `AppShellViewModel` from the new class. Caught by `s_forbiddenInCollaborators`; use delegates.
- Plausible wrong fix 3: make the broadened regex pass by whitelisting more fields, or by weakening it back to `_\w+Sub`. Only `_subscriptions` may be whitelisted.
- Plausible wrong fix 4: reorder anything besides the subscription loop in `DisposeAsync` (a reordered store/persist disposal can lose a queued push write).
- Plausible wrong fix 5: delete a member that XAML or a test fixture binds by name; check `.axaml` and `tests/` first.
- Never raise `FacadeLines`, `s_partialLines`, `s_collaboratorLines` or any other pinned number; merge origin/master (never rebase) and re-measure.

## Definition of done

- [ ] `AppShellViewModelStructureTests.FacadeLines` is at most 760 (below 783) and equals the measured `'\n'` count of `AppShellViewModel.cs`, or, if a 760 target is missed, a measured value strictly below 783 explained in the PR body; `AppShellViewModel.OnPreferencesChanged` is a single call into `ShellPreferencesApplier` and `rg -n "SendFriendRequestAsync" ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs` returns 0 hits.
- [ ] `ShellPreferencesApplier.cs` (and `ProfileModalFactory.cs` if created) are listed in `s_collaboratorLines` at their measured sizes and contain none of the forbidden tokens; `Directory.GetFiles(ShellFolder, "AppShellViewModel*.cs")` still returns only `AppShellViewModel.cs`.
- [ ] `SocketWorkspaceSession.DisposeAsync` uses `for (int i = _subscriptions.Count - 1; i >= 0; i--)`; the renamed contract test asserts the dispose log equals `SessionHarness.SubscribeOrder.Reverse().Select(n => "Dispose:" + n)` before the socket dispose entry, and the idempotency test asserts the log is unchanged after a second `DisposeAsync`.
- [ ] `FindDisposableFields` returns 1 hit for each of the 7 sample shapes in Task 3 and 0 hits for the locals/parameters/comment samples; `NoSubscriptionFieldsInTheFacade` passes on the real facade with only `_subscriptions` whitelisted, and a temporary `private IDisposable? _probe;` added to `SocketWorkspaceSession.cs` makes it fail (verify locally, then remove it).
- [ ] The PR body lists every deleted dead member (file, name, reader search used) or "none found" per file for the nine files named in Task 4; every pinned budget that changed in either architecture test went down, none went up (`git diff` of both test files shows no increased integer).
- [ ] `git diff --name-only origin/master` lists only Declared paths.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)` and no skipped tests.

## Verification

```pwsh
# Run sequentially; never in parallel, never target Nx.sln. Testcontainers suites are left to CI (no Docker here).
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- `WorkspaceViewModel*`, other `SocketWorkspaceSession` partials, `SocketSession` (client), `wasm/**`, server chat room services, contracts and omnichannel packets.
- Reordering room list / presence / object transfer disposal relative to each other (only the subscription loop changes).
