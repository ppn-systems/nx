# 329 — Client interfaces declare no default members: make every body-carrying interface member abstract and lock it with a reflection architecture test

> **Type:** refactor
> **Scope:** `ui/Nx.UI.Core` (four port interfaces), `ui/Nx.UI.Showcase` (two missing explicit implementations), test fakes, `tests/architecture`
> **Depends on:** none. 326 (PR #430) is merged (`ccadfb9c`); it added `IChannelFriendRequestClient? FriendRequestClient { get; }` as an abstract member of `IOmnichannelWorkspaceSession` and already implements it in `SocketWorkspaceSession.cs`, `ShowcaseWorkspaceSession.Omnichannel.cs` and `SecondScopeSession`. Nothing in this prompt touches `FriendRequestClient`. No schema change, no wire change, `WireProtocol.Version` stays 1.
> **Declared paths:**
> - `ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Abstractions/IWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Abstractions/IFilePickerService.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Omnichannel.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs`
> - `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/ProfileAndRoomDetailsTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ClientInterfaceNoDefaultMembersStructureTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/OmnichannelPermissionsChangedOnlyStructureTests.cs`

## Context

Four client port interfaces in `Nx.UI.Core` carry default interface members (members with a body). Each one lets an implementation silently inherit "unsupported" behaviour: the Showcase session never overrides `AgentAvailabilityClient` and a test fake never overrides the oversee calls, so a forgotten member compiles and answers `Forbidden`/`null` at run time instead of failing the build. The rest of the client ports are already fully abstract. This prompt turns every default member into an abstract member, implements each one explicitly in every implementation that was relying on the default, and adds a reflection architecture test so a default member cannot come back in `Nx.UI.Core`, `Nx.Socket`, `Nx.Client.Sessions` or `Nx.Shell`.

## Findings

Scan done over `ui/`, `client/`, `app/`, `wasm/` (and `tests/` for implementers) on `origin/master` `ccadfb9c`. Verified default members (the complete list; `client/`, `app/` and `wasm/` interfaces have none):

- `IOmnichannelWorkspaceSession.IsChannelAccountManager(Guid)` `=> false` — `ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs:43` (its `<summary>` at lines 38-42 says "Defaults to false ... needs no implementation" and must be reworded).
- `IOmnichannelWorkspaceSession.AgentAvailabilityClient` `=> null` — same file `:49`.
- `IWorkspaceSession.ListOverseeRoomsAsync(...)` `=> Task.FromResult((OpStatus.Forbidden, false, ...))` — `ui/Nx.UI.Core/Abstractions/IWorkspaceSession.cs:31-36`.
- `IWorkspaceSession.ReadOverseeRoomHistoryAsync(...)` — same file `:42-47`.
- `IRoomPreferenceWorkspaceSession.RoomPreferencesChanged { add { } remove { } }` (a default event body) — `ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs:20`.
- `IRoomPreferenceWorkspaceSession.SetRoomNotifyLevelAsync(...)` `=> Task.FromResult(OpStatus.Forbidden)` — same file `:34-35`.
- `IFilePickerService.SaveFileWithPathAsync(...)` (an `async` body) — `ui/Nx.UI.Core/Abstractions/IFilePickerService.cs:34-36`.
- `IFilePickerService.SaveToDownloadsAndRevealAsync(...)` `=> Task.FromResult<string?>(...)` — same file `:38-47`.
- `NullPushTokenSource` in `IPushTokenSource.cs:29-48` has bodies but is a `sealed class`, not an interface: out of scope.

Implementations and which defaults each one currently inherits (so what must be added):

- `SocketWorkspaceSession` (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:26`) already implements all of them: `AgentAvailabilityClient` (`:134`), `RoomPreferencesChanged` (`:159`), `IsChannelAccountManager`, oversee calls (`SocketWorkspaceSession.Omnichannel.cs:74,80,84`), `SetRoomNotifyLevelAsync` (`SocketWorkspaceSession.Management.cs:125`). No change there.
- `DesktopFilePickerService` (`app/Nx.Shell/Platform/DesktopFilePickerService.cs:264,296`) and `InMemoryFilePickerService` (`ui/Nx.UI.Showcase/Fakes/InMemoryFilePickerService.cs:122,132`) already implement both picker defaults. No change.
- `ShowcaseWorkspaceSession` already implements `IsChannelAccountManager` (`ShowcaseWorkspaceSession.Omnichannel.cs:36`), the oversee calls (`ShowcaseWorkspaceSession.Oversee.cs:17,28`) and `SetRoomNotifyLevelAsync` (`ShowcaseWorkspaceSession.Management.cs:294`). It does NOT implement `AgentAvailabilityClient` nor `RoomPreferencesChanged` (a search of `ui/Nx.UI.Showcase` finds neither): add both.
- `SecondScopeSession : IWorkspaceSession` (`tests/app/Nx.UI.Tests/SettingsViewModelTests.cs:515`) implements none of: `IsChannelAccountManager`, `AgentAvailabilityClient`, `ListOverseeRoomsAsync`, `ReadOverseeRoomHistoryAsync`, `RoomPreferencesChanged`, `SetRoomNotifyLevelAsync`: add all six, delegating to `_inner` (the pattern used by its other members, e.g. `OmnichannelPermissions => _inner.OmnichannelPermissions` at `:875`).
- `StubFilePickerService : IFilePickerService` (`tests/app/Nx.UI.Tests/ProfileAndRoomDetailsTests.cs:379`) implements neither `SaveFileWithPathAsync` nor `SaveToDownloadsAndRevealAsync`: add both.
- All other test doubles for these ports are NSubstitute substitutes (`Substitute.For<...>`); they need no change. No other class in the repository implements these four interfaces (search `: ...IWorkspaceSession`, `IOmnichannelWorkspaceSession`, `IRoomPreferenceWorkspaceSession`, `IFilePickerService`).
- The architecture test project already references all four assemblies to scan: `Nx.UI.Core`, `Nx.Socket`, `Nx.Client.Sessions`, `Nx.Shell` (`tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj`). Types to anchor `typeof(...).Assembly`: `Nx.UI.Core.Abstractions.IWorkspaceSession`, `Nx.Socket.Abstractions.ISocketSession` (`client/Nx.Socket/Abstractions/ISocketSession.cs:10`), `Nx.Client.Sessions.Abstractions.ISessionTransport`, `Nx.Shell.Services.SocketWorkspaceSession`. `Nx.Shell` also holds `internal` interfaces (`IWorkspaceSessionState`, `IWrapKeyStore`, `IWindowCaptureExclusion`), so scan with `GetTypes()` (non-public included).
- Nit: the prompt-288 test `OmnichannelPermissionsChangedOnlyStructureTests.IOmnichannelWorkspaceSession_EventIsAbstract` (`tests/architecture/Nx.Architecture.Tests/OmnichannelPermissionsChangedOnlyStructureTests.cs:33-39`) is string-based; on current master it contains no `Assert.NotNull(tail)` (verified by search), so that vacuous assertion is already gone. The remaining weakness is that it checks source text. Suspected: none; confirm with a search for `NotNull(tail)` in `tests/` before editing, and delete it wherever it appears if it does.

## Tasks

1. `ui/Nx.UI.Core/Abstractions/IOmnichannelWorkspaceSession.cs`: change to `bool IsChannelAccountManager(Guid channelAccountId);` and `IAgentAvailabilityClient? AgentAvailabilityClient { get; }`. Rewrite the two `<summary>` blocks: `IsChannelAccountManager` keeps "answers from the session's state without a network call; false for an empty or unknown id" and drops "Defaults to false ... needs no implementation"; `AgentAvailabilityClient` keeps "Null means unsupported (offline showcase) and the UI hides the feature".
2. `ui/Nx.UI.Core/Abstractions/IWorkspaceSession.cs`: make `ListOverseeRoomsAsync` and `ReadOverseeRoomHistoryAsync` abstract (end the declaration with `;`, remove the `=>` body and the optional-parameter defaults stay). Reword the `<summary>` text "Sessions without oversee support answer `OpStatus.Forbidden`" to say implementations without oversee support must answer `OpStatus.Forbidden` themselves.
3. `ui/Nx.UI.Core/Abstractions/IRoomPreferenceWorkspaceSession.cs`: `event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged;` and `Task<OpStatus> SetRoomNotifyLevelAsync(Guid roomId, NotifyLevel level, CancellationToken ct = default);`.
4. `ui/Nx.UI.Core/Abstractions/IFilePickerService.cs`: make `SaveFileWithPathAsync` and `SaveToDownloadsAndRevealAsync` abstract (drop `async`, the bodies and the `=>`); keep their parameter lists and `ct = default` defaults unchanged. Remove the `using` lines that become unused only if the build reports them (warnings are errors).
5. `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Omnichannel.cs`: next to `FriendRequestClient`, add `/// <inheritdoc />` + `/// <remarks>Always null: the offline showcase has no agent availability service, so the feature stays hidden.</remarks>` + `public IAgentAvailabilityClient? AgentAvailabilityClient => null;`. Keep behaviour identical to the old default (`null`).
6. `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs`: add an explicit `public event Action<IReadOnlyList<ConversationRoomItem>>? RoomPreferencesChanged { add { } remove { } }` with `/// <inheritdoc />` and a `<remarks>` saying it is never raised because the offline showcase has a single local writer (same wording style as `QuickRepliesChanged` in `ShowcaseWorkspaceSession.Omnichannel.cs`). Add the `using` for `ConversationRoomItem` only if missing.
7. `tests/app/Nx.UI.Tests/SettingsViewModelTests.cs` (`SecondScopeSession`): add the six members listed in Findings, each a one-line delegation to `_inner` (events forwarded with `add => _inner.X += value; remove => _inner.X -= value;`; `AgentAvailabilityClient => _inner.AgentAvailabilityClient;`). Add `using Nx.Contracts.Chat;` if `NotifyLevel` is not resolvable.
8. `tests/app/Nx.UI.Tests/ProfileAndRoomDetailsTests.cs` (`StubFilePickerService`): add `SaveFileWithPathAsync` returning `Task.FromResult<string?>(suggestedFileName)` and `SaveToDownloadsAndRevealAsync` returning `Task.FromResult<string?>(existingLocalPath ?? suggestedFileName)` (exactly the former defaults, so behaviour is unchanged).
9. New `tests/architecture/Nx.Architecture.Tests/ClientInterfaceNoDefaultMembersStructureTests.cs` (2-line PPN Systems header, `namespace Nx.Architecture.Tests;`, `public sealed class ClientInterfaceNoDefaultMembersStructureTests`, no `var`, `this.` rule irrelevant for statics):
   - `private static IReadOnlyList<string> DefaultMembers(Assembly assembly)`: for every `Type t` in `assembly.GetTypes()` where `t.IsInterface`, take `t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)` (accessors `get_`/`set_`/`add_`/`remove_` are methods, so default property and event bodies are caught) and report `t.FullName + "." + m.Name` for each `m` with `!m.IsAbstract && !m.IsStatic`. Static members (static abstract/static virtual helpers, if any) are explicitly allowed.
   - `[Theory]` `Interfaces_DeclareNoDefaultMembers` over four rows: `Nx.UI.Core` (`typeof(Nx.UI.Core.Abstractions.IWorkspaceSession).Assembly`), `Nx.Socket` (`typeof(Nx.Socket.Abstractions.ISocketSession).Assembly`), `Nx.Client.Sessions` (`typeof(Nx.Client.Sessions.Abstractions.ISessionTransport).Assembly`), `Nx.Shell` (`typeof(Nx.Shell.Services.SocketWorkspaceSession).Assembly`); pass the type, not the assembly, in `TheoryData<string, Type>` so xunit can serialise the row; assert `Assert.Empty(DefaultMembers(assembly))` and put the offending member names in the failure message.
   - `[Fact] Scanner_FlagsADefaultInterfaceMember`: a `private interface` nested in the test class with one default method, one default property (`=> 1`) and one default event body (`{ add { } remove { } }`), plus an abstract method; assert `DefaultMembers` over that nested type (refactor the helper to `DefaultMembers(IEnumerable<Type>)` with an assembly overload) returns exactly the three default accessors/methods and not the abstract one. This proves the scan is not vacuous.
   - `[Theory]` `EachAssembly_HasInterfacesToScan` (same four rows): assert the assembly contains at least one interface so a rename that empties the scan fails.
   - `[Fact] OmnichannelPorts_AreTheOnesThatLostTheirDefaults`: for `IOmnichannelWorkspaceSession`, `IWorkspaceSession`, `IRoomPreferenceWorkspaceSession`, `IFilePickerService` assert by name (`GetMethod`/`GetProperty`/`GetEvent`) that `IsChannelAccountManager`, `get_AgentAvailabilityClient`, `ListOverseeRoomsAsync`, `ReadOverseeRoomHistoryAsync`, `add_RoomPreferencesChanged`, `SetRoomNotifyLevelAsync`, `SaveFileWithPathAsync`, `SaveToDownloadsAndRevealAsync` exist and `IsAbstract` is true (so a deletion/rename of the member cannot silently satisfy the scan).
10. `tests/architecture/Nx.Architecture.Tests/OmnichannelPermissionsChangedOnlyStructureTests.cs`: delete any `Assert.NotNull(tail)` if present (none expected); rewrite `IOmnichannelWorkspaceSession_EventIsAbstract` as a reflection test: `EventInfo e = typeof(IOmnichannelWorkspaceSession).GetEvent(nameof(IOmnichannelWorkspaceSession.OmnichannelPermissionsChanged))!;` then `Assert.NotNull(e.AddMethod); Assert.True(e.AddMethod!.IsAbstract); Assert.True(e.RemoveMethod!.IsAbstract);` and drop the three source-string assertions. Remove `using` lines that become unused (`Source` is still used by the other two tests).

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `avalonia-client`, `testing`, `review-gates`. 2-line PPN Systems Apache-2.0 header on the new file, explicit types (`no var`), `this.` on instance members in new non-test code, no `Nx` type prefixes.
- Behaviour must not change: every added implementation returns exactly what the removed default returned (`false`, `null`, `OpStatus.Forbidden`, no-op event) unless the class already had its own override. The Showcase `SetRoomNotifyLevelAsync` keeps returning `OpStatus.Ok`.
- Plausible wrong fix: keeping the bodies and merely adding `new`/explicit overrides, or turning the interfaces into abstract base classes. Wrong: the goal is that the compiler forces every implementer to state its behaviour, and NSubstitute substitutes of these interfaces keep working unchanged.
- Plausible wrong fix 2: loosening the architecture test to skip `Nx.Shell` internals or to allow `async` members. Wrong: any non-abstract, non-static interface member fails the test.
- Do not add a per-file or per-interface size/line pin; the test is purely structural.
- Do not edit `SocketWorkspaceSession*.cs`, `DesktopFilePickerService.cs` or `InMemoryFilePickerService.cs`: they already implement every member (Findings). If a build error shows another implementer, that is a missed file: stop and report it as a blocker issue instead of editing outside `Declared paths`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `IOmnichannelWorkspaceSession.IsChannelAccountManager`, `get_AgentAvailabilityClient`, `IWorkspaceSession.ListOverseeRoomsAsync`, `IWorkspaceSession.ReadOverseeRoomHistoryAsync`, `IRoomPreferenceWorkspaceSession.add_RoomPreferencesChanged`, `IRoomPreferenceWorkspaceSession.SetRoomNotifyLevelAsync`, `IFilePickerService.SaveFileWithPathAsync` and `IFilePickerService.SaveToDownloadsAndRevealAsync` all have `MethodInfo.IsAbstract == true` (test `ClientInterfaceNoDefaultMembersStructureTests.OmnichannelPorts_AreTheOnesThatLostTheirDefaults`).
- [ ] `ClientInterfaceNoDefaultMembersStructureTests.Interfaces_DeclareNoDefaultMembers` passes for `Nx.UI.Core`, `Nx.Socket`, `Nx.Client.Sessions`, `Nx.Shell` (empty offender list), and `Scanner_FlagsADefaultInterfaceMember` passes, proving the scan reports a default method, default property getter and default event accessor.
- [ ] `ShowcaseWorkspaceSession.AgentAvailabilityClient` is `null` and `RoomPreferencesChanged` subscribe/unsubscribe is a no-op (behaviour as before); `SecondScopeSession` and `StubFilePickerService` compile with explicit members.
- [ ] `OmnichannelPermissionsChangedOnlyStructureTests.IOmnichannelWorkspaceSession_EventIsAbstract` uses reflection (`EventInfo.AddMethod.IsAbstract`) and contains no `Assert.NotNull(tail)`.
- [ ] No behaviour test regresses: `Nx.UI.Tests` and `Nx.Architecture.Tests` pass, all builds report `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build ui/Nx.UI.Core/Nx.UI.Core.csproj -c Release
dotnet build ui/Nx.UI.Showcase/Nx.UI.Showcase.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Server-side interfaces (`server/`, `satellites/`): default members there are not part of this prompt and the new test does not scan them.
- Converting `NullPushTokenSource` or any class; adding new ports, packets or members; the `IChannelFriendRequestClient`/`FriendRequestClient` path from 326.
- Changing `SocketWorkspaceSession` partial structure (no new partial files) or any wire contract/manifest.
