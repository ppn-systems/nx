# 215 — Remove every file line-count budget from the architecture tests and from author guidance

> **Owner decision (binding, replaces the earlier "never raise budgets" rule):** per-file line-count budgets, pins, caps and line-sum caps in architecture tests are pointless and must all be removed. Design is enforced by structural rules instead (forbidden references, dependency direction, required types, interface segregation, no new partials). From now on nobody pins or "lowers" a line count anywhere.
>
> **Coordinator decisions (binding):**
> - Dev phase; this prompt changes no production code, no wire contract, no migration, `WireProtocol.Version` stays 1.
> - Never rebase: merge `origin/master` into the branch if it moved. Executor has no Docker: run only the `Verification` commands below. Never skip or weaken a test; every test that also checks something structural keeps that part.
> - Never write the abbreviation "Org"; no `Nx` prefix on C# type names; no project or type names with `Admin`/`Core`; no new `partial` class.

> **Type:** test (plus docs for author guidance)
> **Scope:** `tests/architecture/Nx.Architecture.Tests` (line-count logic only) and `.agents/skills` author guidance. No production code.
> **Depends on:** none. `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs` is also touched by an in-flight PR (agent availability); the coordinator sequences merges, so on conflict keep both sides (the other PR adds collaborator entries; drop only their line numbers).
> **Branch:** `test/215-remove-line-count-budgets`
> **Commit read:** `origin/master` at `326e6d2f` (all `path:line` below are from that commit; if master moved, re-run each quoted `git grep` before editing).
> **Declared paths:**
> - `tests/architecture/Nx.Architecture.Tests/AppShellViewModelStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChatHandlerStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChatRoomLifecycleStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ContactApplicationStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/DataSubjectPersistenceStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/HostCompositionStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/IdentityHandlerStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelApplicationStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelInboundWorkerStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelPersistenceStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/RealtimeStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/SettingsAndContactsViewModelStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/SocketWorkspaceSessionStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/WorkspaceViewModelStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/NoLineBudgetTests.cs` (new)
> - `.agents/skills/csharp-aot/SKILL.md`
> - `.agents/skills/prompt-author/SKILL.md`
> - `.agents/skills/do-not-do/SKILL.md`

## Context

Architecture tests currently pin a maximum line count per file ("measured after prompt N; lower these, never raise them"), plus line-sum caps and "boilerplate allowance" constants. They fail legitimate work (a feature that adds 36 lines to `RoomListPushService.cs` trips the pinned 161) without protecting any design property: the real properties are "collaborators do not reference the facade", "no new partials", "one interface per store", which stay. This prompt deletes every line-count assertion and the helpers that only serve them, keeps and where cheap strengthens the structural assertions in the same files, adds one guard test so the budgets cannot return, and removes the guidance that tells authors to pin budgets. Member-count and constructor-parameter checks are not line counts and are kept (see Constraints).

## Findings

All verified by `git grep` on `326e6d2f`. Every line-count check in the project is inside `tests/architecture/Nx.Architecture.Tests`; `git grep -nE "lines \(max|exceeds the pinned|MaxLines" -- tests ':!tests/architecture'` finds nothing (other projects only have unrelated "Measured" comments).

Verified inventory of budgets to remove (file:line = where the number or check lives):

1. `AppShellViewModelStructureTests.cs`: `FacadeLines = 747` (:20), `s_collaboratorLines` six caps 257/97/62/181/88/31 (:24-31), facade line check (:59-63), per-collaborator line check (:94-98), `CountLines` helper (:121), comment :19, summary "Caps the size" (:13).
2. `ChatHandlerStructureTests.cs`: `s_fileLines` nine caps 259/290/175/525/73/175/110/73/180 and the "sum 1,860" comment (:19-31), test `ChatHandlers_EachFileStaysWithinMeasuredBudget` (:38-72: per-file cap, `total` vs `Values.Sum()`). `s_fileLines.Count` is also used at :86.
3. `ChatRoomLifecycleStructureTests.cs`: `s_fileLines` 267/256/65 (:19-26), `PreSplitLines = 500` (:28), `BoilerplateAllowance = 88` (:29), test `RoomLifecycleServices_EachFileStaysWithinMeasuredBudget` (:38-50).
4. `ContactApplicationStructureTests.cs`: `lines <= 360` (:24-25) and `lines <= 230` (:38-39).
5. `DataSubjectPersistenceStructureTests.cs`: test `DataSubjectStoreFiles_StayWithinMeasuredBudget` (:94-122) with seven budgets 330/90/190/230/140/80/260.
6. `HostCompositionStructureTests.cs`: `s_budgets` twelve caps (:17-31, Program 113, Startup 187, HostPreflight 42, PostgresHost 156, PostgresStores 79, StorageComposition 64, StorageServices 24, HostWorkers 165, HandlerRegistration 143, HostServices 58, DispatchPipeline 49, ResumeGateComposition 31), test `HostCompositionFiles_StayWithinBudget` (:39-47), summary text "with pinned line budgets" (:13).
7. `IdentityHandlerStructureTests.cs`: `s_fileLines` nine caps 93/190/345/290/193/190/93/209/103 and "sum 1,706" comment (:19-31), test `IdentityHandlers_EachFileStaysWithinMeasuredBudget` (:38-72). `s_fileLines.Count` used at :86.
8. `OmnichannelApplicationStructureTests.cs`: `lines <= 150` in `OmnichannelService_IsAThinFacade` (:67-68) and `RoutingService_IsAThinFacade` (:119-120); test `OmnichannelApplicationFiles_StaySmall` (:150-177, caps 450 collaborator / 800 other).
9. `OmnichannelInboundWorkerStructureTests.cs`: `lines <= 200` (:33-34), `<= 197` (:83-84), `<= 150` (:133-134), `<= 90` (:179-180). The `parameters.Length <= 8` at :120 is a constructor-parameter check, kept.
10. `OmnichannelPersistenceStructureTests.cs`: test `OmnichannelPersistenceFiles_StaySmall` (:~137-183: ports 200, files 900, `Postgres*Store.cs` 500).
11. `PortalViewModelStructureTests.cs`: `s_budgets` sixteen caps (:20-38, AdminSession 579 ... MemberEraseDialog 93), test `PortalViewModelFiles_StayWithinBudget` (:66-75), summary text "pinned line budgets" (:15).
12. `RealtimeStructureTests.cs`: `FacadeMaxLines = 210` (:20), `s_collaboratorCaps` eleven caps (:22-34), facade line check (:57-58), test `RealtimeCollaborators_StaySmall` (:65-76). The summary at :12 says "small files".
13. `SettingsAndContactsViewModelStructureTests.cs`: `SettingsLines = 665`, `ContactsLines = 226` (:17,:20), `s_settingsCollaboratorLines` 143/133 and `s_contactsCollaboratorLines` 448/186/232/23/104 (:23-35), the `lines` parameter and check in `AssertFacadeWithinBudget` (:105-122), per-collaborator check in `AppendCollaboratorViolations` (:150-154), `CountLines` (:163), test names `*_StaysWithinMeasuredBudget` (:65,:74).
14. `SocketWorkspaceSessionStructureTests.cs`: `s_partialLines` eleven caps (:19-31), `s_collaboratorLines` twenty-six caps (:34-61, includes `RoomListPushService.cs` = 161), `PartialsStayWithinMeasuredBudget` per-file cap and sum (:94-123), per-collaborator line check (:139-143), `CountLines` (:435), summary "Caps the size" (:13).
15. `WorkspaceViewModelStructureTests.cs`: `MeasuredTotalLines = 3840` (:21), `s_measuredFileLines` eleven caps (:24-36), per-file/total checks (:105-120,:150), collaborator `lines > 400` check (:149-154), summary "Caps the size" (:13).

Verified guidance that tells authors to pin or limit lines:
- `.agents/skills/csharp-aot/SKILL.md:47`: "File size | Split into partials ... only past ~800 lines".
- Executed prompts 196, 198, 200 etc. carry "pin budgets / never raise budgets" text, and the orchestrator common instructions say "never raise existing line budgets". Executed prompts under `docs/execution/` are history and are NOT edited. `.agents/skills/prompt-author/SKILL.md` and `.agents/skills/do-not-do/SKILL.md` contain no budget rule today (grep for `budget|pinned|never raise` over `.agents` and `AGENTS.md` returns nothing relevant), so Task 9 adds the prohibition there.

Suspected: none.

## Tasks

Work file by file. In every file also delete usings that become unused and any helper only the removed code used (verify each with `git grep` before deleting). Keep `Assert`-based structure checks exactly as they are unless stated.

1. **AppShellViewModelStructureTests.cs.** Delete `FacadeLines`, `s_collaboratorLines` dictionary, `CountLines`, the line checks, and the "Measured after prompt 196" comment. Replace the dictionary with `private static readonly string[] s_collaboratorFiles` holding the six file names. Rename `AppShellViewModel_StaysWithinMeasuredBudget` to `AppShellViewModel_IsASingleFileWithBoundedMembers` and keep the "only `AppShellViewModel.cs`, no partial" check plus the `[RelayCommand]` and `[ObservableProperty]` count checks. Rename `ShellCollaborators_AreSmallAndDoNotReachBack` to `ShellCollaborators_DoNotReachBack` and keep the file-exists, forbidden-token and file-I/O checks. Fix the summary ("Caps the size of" -> "Keeps ... a single file with bounded commands").
2. **ChatHandlerStructureTests.cs.** Replace `s_fileLines` with `string[] s_handlerFiles` (nine names). Replace the budget test with `ChatHandlers_RequiredFilesExist` asserting every name in `s_handlerFiles` exists in `HandlersFolder`; do not forbid additional handler files. In `ChatHandlers_ConstructorsTakeOnlyNarrowInterfaces` replace `Assert.Equal(s_fileLines.Count, handlerTypes.Length)` with `Assert.True(handlerTypes.Length >= s_handlerFiles.Length, ...)`. Remove both measured comments.
3. **ChatRoomLifecycleStructureTests.cs.** Delete `s_fileLines`, `PreSplitLines`, `BoilerplateAllowance`, the budget test and the measured comment. Add `RoomLifecycleServices_EachInItsOwnFile` asserting `RoomCreationService.cs`, `RoomMembershipService.cs`, `ConnectionRoomBinder.cs` exist in `ApplicationFolder` (the old test implicitly required them).
4. **ContactApplicationStructureTests.cs.** Delete the two `lines` variables and asserts only; keep the `DoesNotContain` loops.
5. **DataSubjectPersistenceStructureTests.cs.** Replace `DataSubjectStoreFiles_StayWithinMeasuredBudget` with `DataSubjectStoreFiles_Exist` asserting the same seven files exist (names only, no counts, drop `Assert.Equal(7, ...)`). Keep every other test.
6. **HostCompositionStructureTests.cs.** Replace `s_budgets` with `string[] s_compositionFiles` (same twelve paths) and `HostCompositionFiles_StayWithinBudget` with `HostCompositionFiles_Exist`. Fix the summary ("with pinned line budgets," removed; keep "a pinned startup side-effect order").
7. **IdentityHandlerStructureTests.cs.** Same treatment as task 2 with `s_handlerFiles` and `IdentityHandlers_RequiredFilesExist`; `Assert.True(handlerTypes.Length >= s_handlerFiles.Length, ...)` at :86.
8. **OmnichannelApplicationStructureTests.cs.** Delete the two facade `lines` asserts. Delete `OmnichannelApplicationFiles_StaySmall` entirely, then add `OmnichannelApplicationServiceFiles_Exist` that asserts every entry of the existing `s_serviceFiles` exists under `ApplicationOmnichannelFolder`'s folder (keeps the "scanned >= 15" intent as a required-type check). Remove now-unused members (`collaborators` set etc.) only if unused elsewhere.
9. **OmnichannelInboundWorkerStructureTests.cs.** Delete the four `lines` asserts (keep the forbidden-word, method-set and `<= 8` parameter checks).
10. **OmnichannelPersistenceStructureTests.cs.** Delete `OmnichannelPersistenceFiles_StaySmall`. Port/store segregation tests (`methods (max 8)`, total 15, removed composite store) already cover structure and stay.
11. **PortalViewModelStructureTests.cs.** Replace `s_budgets` with `string[] s_portalFiles` and the budget test with `PortalViewModelFiles_Exist`. Fix the summary ("pinned line budgets," removed). Keep the security-invariant tests untouched.
12. **RealtimeStructureTests.cs.** Delete `FacadeMaxLines`, the facade `lines` assert, and `RealtimeCollaborators_StaySmall`; replace `s_collaboratorCaps` with `string[] s_collaboratorFiles` and add `RealtimeCollaborators_Exist` (file exists check). Keep try/catch and forbidden-word checks. Fix summary ("small files" removed).
13. **SettingsAndContactsViewModelStructureTests.cs.** Delete the two `*Lines` constants, convert both caps dictionaries to `string[]`, drop the `lines` parameter and check from `AssertFacadeWithinBudget` (rename `AssertFacadeIsSingleFileWithBoundedMembers`), drop the per-collaborator line check, delete `CountLines`. Rename tests to `SettingsViewModel_IsASingleFileWithBoundedMembers`, `ContactsViewModel_IsASingleFileWithBoundedMembers`, `SettingsAndContactsCollaborators_DoNotReachBack`. Keep no-partial, command/property counts, missing-file and forbidden-token checks.
14. **SocketWorkspaceSessionStructureTests.cs.** Delete `s_partialLines` caps and replace with `string[] s_allowedPartials` (the eleven names) used for a no-new-partial rule: rename the test `SocketWorkspaceSession_HasNoPartialsBeyondTheAllowedSet` and make it fail only for an on-disk `SocketWorkspaceSession*.cs` not in the set (deleting a partial is allowed; no sum check). Convert `s_collaboratorLines` to `string[] s_collaboratorFiles` (keep every name, including `RoomListPushService.cs`; keep any entry added by the in-flight PR), drop the line check in `Collaborators_AreSmallAndDoNotReferenceTheFacade` (rename `Collaborators_DoNotReferenceTheFacade`), update the `foreach` in `NewTypes_HaveNoNxOrCorePrefix` (`s_collaboratorLines.Keys` -> `s_collaboratorFiles`), delete `CountLines`, fix the summary. Keep forwarding-partials, lock, store-ownership, subscription and comment-preservation tests.
15. **WorkspaceViewModelStructureTests.cs.** Delete `MeasuredTotalLines`, convert `s_measuredFileLines` to `string[] s_allowedPartials` and relax the exact-set comparison to "no on-disk `WorkspaceViewModel*.cs` outside the allowed set" (so extraction that deletes a partial passes, a new partial fails). Delete per-file/total line checks and the `lines > 400` collaborator check. Keep `MeasuredObservableProperties` and `MeasuredRelayCommands` caps (not line counts; rename the constants `MaxObservableProperties`/`MaxRelayCommands` and the test `WorkspaceViewModel_HasNoNewPartialsAndBoundedMembers`; drop the "measured at a9dc583" comment). Rename `WorkspaceCollaborators_AreSmallAndDoNotReachBack` to `WorkspaceCollaborators_DoNotReachBack`. Fix the summary.
16. **New `NoLineBudgetTests.cs`** (`Nx.Architecture.Tests`, standard 2-line header, explicit types, no `var`): `ArchitectureTests_ContainNoLineCountBudget` scans every `*.cs` under `tests/architecture/Nx.Architecture.Tests` (skip `obj/`, `bin/`, and this file by `Path.GetFileName`) and fails listing `file:line` for any line matching a forbidden idiom. Build the idiom strings from concatenated pieces so this file never matches itself: `.Count(c => c == '\n')`/`Count(static c => c == '\n')`, `ReadLines(` followed later on the same line by `.Count()`, `ReadAllLines(` ... `.Length` used with a numeric `<=`/`>` comparison on a later line is NOT scanned (too fuzzy); scan only these regexes: `==\s*'\\n'\)` , `\.ReadLines\([^)]*\)\.Count\(\)`, `\bMaxLines\b`, `\bCountLines\b`, `lines\s*(<=|>)\s*\w+`, `exceeds the pinned`, `StaysWithin\w*Budget|MeasuredBudget`, `Allowance`. Also add `ArchitectureTests_ContainNoMeasuredOrPinnedLineComments` failing on a comment line containing `lines counted as` or `lower these`. Add a self-test `LineBudgetScan_FlagsASyntheticOffender` that runs the same scanning helper over an in-memory string such as `"int lines = x.Count(c => c == '\\n'); if (lines > cap)"` and asserts at least one hit, so the scanner cannot silently go blind.
17. **Skills.** `.agents/skills/csharp-aot/SKILL.md:47`: replace the row with `| File size | Keep one cohesive type per file; split by responsibility into collaborators, not by line count. Never add a line-count limit or pin | Design is enforced structurally (dependency direction, forbidden references, no new partials)`. `.agents/skills/prompt-author/SKILL.md`: add under step 5 Self-check a bullet "Never write a task or Definition of Done item that pins, caps or lowers a file line count (no 'budget', 'measured size', 'never raise'); enforce the design with a structural assertion instead (forbidden references, dependency direction, required types, interface segregation, no new partials)". `.agents/skills/do-not-do/SKILL.md`: add one row in the table that fits (Data access/architecture section) "Add or raise a per-file line-count budget, pin or cap in a test, prompt or doc | Assert structure (forbidden references, dependency direction, no new partials, required types) | `Nx.Architecture.Tests` (`NoLineBudgetTests`), `prompt-author`".
18. Final sweep, run and paste output in the PR body: `git grep -nE "lines counted|never raise|lower these|exceeds the pinned|MaxLines|CountLines|StaysWithin|MeasuredBudget|Allowance|PreSplit" -- tests/architecture .agents AGENTS.md` returns no match except inside `NoLineBudgetTests.cs`. List in the PR body every removed budget (items 1-15 above with their numbers).

## Constraints

- `do-not-do`, `testing`, `review-gates`, `csharp-aot`: 2-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members, `StringComparison.Ordinal`; no production code edited.
- Plausible wrong fix 1: deleting a whole test that also checks structure (forbidden tokens, no-partial, file I/O, constructor width, single interface, deleted facade). Strip only the line part; each renamed test above keeps its structural assertions.
- Plausible wrong fix 2: replacing line caps with new "generous" caps or comment-only notes. No number of lines may remain in any assertion.
- Plausible wrong fix 3: removing `[RelayCommand]`/`[ObservableProperty]` counts, method-count caps (`max 5/8/9`) and constructor-parameter caps. These are not line counts and stay in this prompt; the coordinator may remove them separately.
- Do not edit executed prompts under `docs/execution/`.
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `git grep -nE "exceeds the pinned|lines \(max|MaxLines|CountLines|BoilerplateAllowance|PreSplitLines|MeasuredTotalLines|FacadeLines|FacadeMaxLines|SettingsLines|ContactsLines" -- tests/architecture` prints nothing except lines inside `NoLineBudgetTests.cs`.
- [ ] `NoLineBudgetTests.ArchitectureTests_ContainNoLineCountBudget`, `ArchitectureTests_ContainNoMeasuredOrPinnedLineComments` and `LineBudgetScan_FlagsASyntheticOffender` pass; temporarily re-adding `lines > 10` to any architecture test makes the first fail (executor verifies once locally, then reverts).
- [ ] Tests kept and passing with structural assertions intact: `ChatHandlers_ConstructorsTakeOnlyNarrowInterfaces`, `RoomLifecycleServices_ConstructorsStayNarrow`, `RoomLifecycleServices_ImplementExactlyOneChatInterface`, `ShellCollaborators_DoNotReachBack`, `Collaborators_DoNotReferenceTheFacade`, `WorkspaceCollaborators_DoNotReachBack`, `ContactRelationshipService_HasNoRoomMembershipDependencies`, `InboundWorker_IsTheLoopOnly`, `RealtimePublisher_IsAThinFacade` (name unchanged, still checks no try/catch and forbidden words).
- [ ] `RoomListPushService.cs` may grow beyond 161 lines without failing any architecture test (no remaining reference to its size).
- [ ] A new `SocketWorkspaceSession.Foo.cs` or `WorkspaceViewModel.Foo.cs` partial still fails `SocketWorkspaceSession_HasNoPartialsBeyondTheAllowedSet` / `WorkspaceViewModel_HasNoNewPartialsAndBoundedMembers`.
- [ ] `.agents/skills/csharp-aot/SKILL.md` no longer says "~800 lines"; `prompt-author` and `do-not-do` carry the new rule.
- [ ] Architecture test project passes with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
git grep -nE "lines counted|never raise|lower these|exceeds the pinned|MaxLines|CountLines|StaysWithin|MeasuredBudget|Allowance|PreSplit" -- tests/architecture .agents AGENTS.md
```

## Out of scope

- Any production code, including splitting or shrinking files that were previously near their caps.
- Member-count, method-count and constructor-parameter caps (kept).
- Editing already-executed prompts in `docs/execution/`.
- Line or size limits outside `tests/architecture` (none exist) and CI size checks.
