# 364 — Remove tests that only pin source text, and test-only production code

> **Type:** test
> **Scope:** `shared: tests and dead code`
> **Depends on:** none (runs in parallel with 355, 360, 361, 363, 365 to 367)
> **Declared paths:**
> - `tests/architecture/Nx.Architecture.Tests/**` except the files under "Owned by other prompts" below
> - `server/Nx.Domain/Chat/RoomAuthorizer.cs`, `server/Nx.Domain/Storage/StoragePresignMethod.cs`
> - `server/Nx.Domain/Omnichannel/Inbox/ContactMergeChainPolicy.cs`
> - `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs`
> - `wasm/Nx.Web.ViewModels/Configuration/ServerOptions.cs`
> - `ui/Nx.UI.ViewModels/Composer/ComposerLimits.cs`
> - `tests/server/Nx.Application.Tests/ContactMergeChainPolicyTests.cs`, and test files that call a member deleted by task 4
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.Oversee.cs`, `tests/server/Nx.Server.TestDoubles/InMemoryInboxQueryStore.cs`
> - `tests/app/Nx.UI.Tests/ComposerLimitsTests.cs`
> - new behaviour test files required by task 1
> - `.agents/skills/testing/SKILL.md`

## Owned by other prompts

Prompts running at the same time own these files of `Nx.Architecture.Tests`; do not edit or delete them: `ChannelKindSwitchGuardTests`, `GroupAvatarStructureTests`, `OmnichannelInboundWorkerStructureTests`, `ConversationHistoryLoadStructureTests`, `ZaloBackfillStructureTests`, `ZaloGroupReceiveStructureTests`, `ZaloInboundClassifierStructureTests`, `SidecarWebhookStructureTests`, `StoreInterfaceCallerGuardTests`, `DeployHardeningTests`, `DeploymentConfigParityTests`, `MessengerDeploymentWiringTests`, `ClientChannelKindGuardTests`, `ChannelKindProductionGuardTests`, `AccountAccessPolicyStructureTests`, `IdentityAndPushBoundaryTests`, `IdentityHandlerStructureTests`, `MemberTargetAuthorityStructureTests`, `ChatReadPathStructureTests`, `MessagePageHydrationStructureTests`, `ChatHandlerReplyStructureTests`, `ChatHandlerStructureTests`, `HideMessageForMeStructureTests`, `RoomSharingBlockedStructureTests`. A later prompt finishes them.

## Context

`Nx.Architecture.Tests` has about 130 test files. Many of them open one source file and assert that it contains, or does not contain, a certain call or name. They prove nothing at run time, and they fail on a correct refactor: prompts 356 to 363 all had to edit them. The owner asked to delete tests judged useless and dead code (2026-12-22).

## Findings

- Verified: `*StructureTests.cs` files such as `ConversationMarkerStructureTests`, `ZaloFriendRequestStructureTests`, `ZaloBackfillStructureTests` and `SharedMediaStorageStructureTests` read single named files and match strings in them.
- Verified, by counting identifiers in production code: these are used only by tests or by nothing: `ContactMergeChainPolicy`, `RoomAuthorizer.IsOverseeable`, `StoragePresignMethod` helper `IsClientMethod`, `SqlEnumValues.ReactionNone`, `SqlEnumValues.DataSubjectRequestKindGroupSenderErasure`, `ServerOptions.GetWebSocketUri`, `ComposerLimits.Utf8ByteCount`.
- Verified: `[RelayCommand]` methods, packet handlers, P/Invoke struct fields and JSON model properties also look unused in a name count, but are used by generated code, the dispatcher or the layout. They are not dead.
- Suspected: `InboxQuerySql.cs` has a comment that a constant "must equal" one in `ContactMergeChainPolicy`. If the depth limit is still tested through SQL, delete the policy and keep the limit beside the SQL; otherwise keep that behaviour covered by an integration test first.

## Tasks

1. Classify every `[Fact]`/`[Theory]` of the declared files in `tests/architecture/Nx.Architecture.Tests`:
   - **Keep** when it guards a rule across a whole project or tree, or a rule of `AGENTS.md`: tenant isolation of SQL, permission declarations, secrets and personal data in logs, push and audit payloads, forbidden cryptography or packages, AOT, project references and layering, wire and opcode rules, channel neutrality, HTTP surface, deployment files, licences, CSP.
   - **Delete** when it reads one or a few named files and pins how they are written (a call, a name, an order, a count, a partial-class split), and either a behaviour test covers the outcome or no outcome is at stake.
   - **Replace first** when it is the only protection of a real outcome (query count, single round trip, no full reload, bounded concurrency): add a behaviour test in the matching test project, or keep it and say why.
2. Delete test files left empty and helpers no longer used.
3. In the other test projects delete only tests of the members removed by task 4. Everything else there stays.
4. Delete each production member in Findings after confirming with a tree-wide search (including `.axaml`, `.razor`, SQL and generated-code entry points) that nothing uses it, together with its tests. If one is used, keep it and note it.
5. Add to `.agents/skills/testing/SKILL.md` under Non-negotiables: a test must fail because behaviour or a tree-wide rule broke, never because one file is written differently; source-text assertions on a single named file are not accepted.
6. The PR body has a table with one row per deleted test class: number of tests, reason, and the test that covers the outcome (or "none at stake").

## Constraints

- `testing`, `review-gates`, `do-not-do`: no isolation, permission, privacy, secrecy, wire, idempotency or retry coverage may be lost. When in doubt, keep the test.
- Plausible wrong fixes: deleting whole files by name pattern; deleting a test because it fails; weakening an assertion instead of deciding; removing MVVM commands that a name count reports as unused.
- `InMemoryChatStore.Oversee.cs` uses `RoomAuthorizer.IsOverseeable`; a test double is not a production use, so inline the rule there.
- Before opening the PR, fetch `origin/master`; if it moved, merge it into the branch (no rebase) and run the verification again. Where master edited a file this prompt deletes, the deletion wins only if the edited test still meets the **Delete** rule.
- Do not set or mention a target number of tests.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] No remaining architecture test in the declared files asserts on the text of a single named production `.cs` file unless the PR table lists it under "kept" with its reason.
- [ ] Every member in Findings is gone, or is listed in the PR with the place that uses it.
- [ ] The deletion table of task 6 is in the PR body and covers every deleted test class.
- [ ] The skill rule of task 5 is present.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Product behaviour, packets, SQL semantics, CI workflows, and refactoring beyond removing dead members.
