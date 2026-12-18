# 41 — Keep the app signed in: shared session lifecycle (`Nx.Client.Sessions`), token vault, restore on start and automatic reconnect

> **Type:** feat
> **Scope:** `client/sessions` (new project) + `client/socket` + `app/shell` startup and gateway + `ui` shell/workspace view models; `shared: Nx.sln`, `**/*.slnx`, architecture tests, CI test list, localization resources
> **Depends on:** 37 (merged). **Sequencing: dispatch only after prompt 32 is merged**, then cut the branch from freshly fetched `origin/master`. A disjoint file set is not possible: this prompt must add strings to `ui/Nx.UI.Core/Resources/Strings.resx` and `Strings.en.resx`, which prompt 32 also edits. Exact overlap with prompt 32's declared paths: `app/Nx.Shell/Services/SocketWorkspaceSession.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, and new files under `tests/app/Nx.UI.Tests/**`. This prompt keeps its edits in those two `.cs` files to a few lines each (Tasks 8 and 11) and puts everything else in new partial files. It does **not** touch any omnichannel file of prompt 32: `SocketWorkspaceSession.Omnichannel.cs`, `OmnichannelModelMapper.cs`, `IOmnichannelWorkspaceSession.cs`, `ConversationRoomItem.cs`, `WorkspaceViewModel.Composer.cs`, `WorkspaceViewModel.Omnichannel.cs`, `ConversationTimelineView.axaml`, `ConversationListView.axaml`, `client/Nx.Socket/Session/SocketSession.Omnichannel.cs`, `client/Nx.Socket/Abstractions/IOmnichannelSocketClient.cs`.
> **Branch:** `feat/41-desktop-persistent-session-and-reconnect`
> **Declared paths:**
> - `client/Nx.Client.Sessions/**` (new project)
> - `tests/client/Nx.Client.Sessions.Tests/**` (new test project)
> - `client/Nx.Socket/Abstractions/IIdentitySocketClient.cs`
> - `client/Nx.Socket/Session/SocketSession.cs`
> - `client/Nx.Socket/Session/SocketSession.Identity.cs`
> - `tests/client/Nx.Socket.Tests/SocketSessionIdentityTests.cs`
> - `tests/server/Nx.Host.Tests/IdentityWebSocketIntegrationTests.cs` (one new test; no file under `server/` changes)
> - `app/Nx.Shell/Nx.Shell.csproj`
> - `app/Nx.Shell/ShellApplication.cs`
> - `app/Nx.Shell/Platform/FileSessionTokenVault.cs` (new)
> - `app/Nx.Shell/Platform/DesktopSessionTokenVault.cs` (new)
> - `app/Nx.Shell/Platform/SessionVaultHost.cs` (new)
> - `app/Nx.Shell/Serialization/SessionVaultJsonContext.cs` (new)
> - `app/Nx.Shell/Services/SocketSessionTransport.cs` (new)
> - `app/Nx.Shell/Services/ServerConnectionGateway.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs` (constructor parameter and two calls only)
> - `app/Nx.Shell/Services/SocketWorkspaceSession.Connection.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/ISessionConnectionWorkspaceSession.cs` (new)
> - `ui/Nx.UI.Core/Abstractions/ISessionRestoreGateway.cs` (new)
> - `ui/Nx.UI.Core/Models/WorkspaceConnectionState.cs` (new)
> - `ui/Nx.UI.Core/Storage/ClientStoragePaths.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.ViewModels/Onboarding/ChooseServerViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (three small edits only)
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Connection.cs` (new)
> - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`
> - `tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj`
> - `tests/app/Nx.UI.Tests/FileSessionTokenVaultTests.cs`, `SessionRestoreShellTests.cs`, `WorkspaceReconnectTests.cs`, `SocketWorkspaceConnectionTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs`, `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj`
> - `Nx.sln`, `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, `tests/Nx.Tests.slnx`
> - `.github/workflows/ci.yml` (one added test line)
> - `AGENTS.md` (Repository Layout bullets only), `.agents/skills/avalonia-client/SKILL.md`, `.agents/skills/avalonia-client/reference/solution-layout-and-mvvm.md`
> - `docs/execution/41-desktop-persistent-session-and-reconnect.md`

## Context

The owner approved a client refactor wave (wave 4) and an audit found a real functional gap in the Avalonia app: a user must type the password at every launch, a dropped connection is never re-established, a server-side revocation is ignored, and sign-out never tells the server. The web portal already has a correct rotating-token session (`AdminSession`); the app has none of it. This prompt adds one shared, UI-free project, `client/Nx.Client.Sessions`, that holds the session lifecycle state machine with the portal's token rules, and wires the app to it: an OS-protected token vault, restore on start with cached data shown first, reconnect with backoff, sign-out on revocation, and a real `SignOutSession` on explicit sign-out. `AGENTS.md` rules that bound the work: all commands are Nalix packets, the pinned key is used with `AllowTofu = false`, the app is Native AOT, and (owner rule, prompt 5) signing out never deletes local data.

**Sharing decision (made here, not open):** build `Nx.Client.Sessions` for the app with the same rules and tests as the portal, and leave the portal on its own `AdminSession`. Migrating `AdminSession` onto the new project is the named follow-up "Portal: move `AdminSession` onto `Nx.Client.Sessions`". Reason: `AdminSession` (654 lines) mixes the token rules with portal-only concerns that cannot move in the same PR without a redesign — see Finding 4.

## Findings

All facts were read from `origin/master` at `48b079b` (`git show origin/master:<path>`). Nothing was compiled or run. Prompt 32 was read from the working tree.

1. Verified: the real start flow is choose server → TOFU pin → sign in → workspace. `ShellApplication.OnFrameworkInitializationCompleted` builds the gateway and the shell and attaches a session only for the demo (`app/Nx.Shell/ShellApplication.cs:51`, `:59-74`). `AppShellViewModel.IsShowingChooseServer` defaults to `true` (`ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs:155`). `ChooseServerViewModel` calls `ProbeServerAsync` (`:164`), `TrustAndPinHostAsync` (`:202`) and `SignInWithPasswordAsync` (`:236-271`), then `AppShellViewModel.AttachSessionAsync` (`AppShellViewModel.cs:239-283`).
2. Verified: the app never stores or reuses a session. `ServerConnectionGateway.SignInWithPasswordAsync` (`app/Nx.Shell/Services/ServerConnectionGateway.cs:136-222`) reads `OrganizationId`, `MemberId`, `DisplayName`, `EffectivePermissions` and `MustChangePassword` from the reply and drops `SessionToken`, `DeviceSessionId`, `RoleSlugs` and `HomeNodeWebSocketUrl`. It sends a new random device id at every sign-in (`:170`, `Guid.CreateVersion7()`). `git grep` for `AuthenticateSessionAsync`, `SubscribeSessionRevoked`, `IsNegotiated` and `SessionToken` under `app/` and `ui/` returns nothing: no restore, no revocation handling, no reconnect. The only identity push the app handles is `MemberPermissionsChanged` (`app/Nx.Shell/Services/SocketWorkspaceSession.cs:80`, `SocketWorkspaceSession.OmniGuards.cs:22-27`, added by prompt 35).
3. Verified: sign-out is local only. `AppShellViewModel.SignOutActiveScopeAsync` (`AppShellViewModel.cs:373-424`) unregisters push, disposes the workspace and shows the choose-server screen; no packet is sent. `SignOutSession` exists on the wire (`contracts/Nx.Contracts.Identity/IdentityOpCode.cs:19`, `0x1006`; `C2S/SignOutSession.cs:16-24`, one field `AllDevices`) and on the server (`server/Nx.Handlers/Identity/IdentityHandlers.cs:183-203`), but no client code sends it (`git grep SignOutSession -- client app wasm ui` is empty). The portal signs out with `RevokeDeviceSession` instead (`wasm/Nx.Web.ViewModels/Session/AdminSession.cs:286`, `:618`).
4. Verified: `AdminSession` cannot be extracted as is. In its 654 lines the token rules are interleaved with: the administration access gate that revokes the session (`AdminSession.cs:214-223`, `:408-417`), the must-change-password pending token (`:227-235`, `:268-275`), configuration status (`:127-142`), the cross-tab lock and the storage-event subscription (`:144`, `:329-331`, `:501-505`, `:524-534`), a public `Client => _session` used by every screen (`:119`), and a **new** `ISocketSession` per connection attempt from a factory (`:428`). The app needs the opposite: one long-lived `SocketSession` that `SocketWorkspaceSession` holds in a `readonly` field with ten push subscriptions (`SocketWorkspaceSession.cs:31`, `:71-80`). Its 15 tests (`tests/wasm/Nx.Web.Tests/AdminSessionTests.cs`, 372 lines) assert lock order and vault calls on NSubstitute sessions.
5. Verified: the rules to copy from the portal: the vault is re-read before every authenticate (`AdminSession.cs:349`); an OK reply with an empty rotated token keeps the stored token (`:383`); a transport failure or a transient status (`RateLimited`, `Unavailable`, `Fault`, `:647-648`) leaves the vault untouched (`:372-376`, `:391-394`); only a server rejection clears it (`:396-398`); `SessionRevoked` clears it (`:508-516`); the connection is polled every 3 s (`:37`, `:571-577`).
6. Verified: server behaviour the client must match (`server/Nx.Application/Identity/IdentitySessionService.cs`): a device id different from the one used at sign-in is answered `SessionRevoked` (`:202-205`), so the device id must be stable and stored; the overlap branch answers OK with `RotatedSessionToken = string.Empty` (`:280-298`); a normal resume mints a new token (`:300-320`); a retired token after the overlap window revokes the session (`:220-255`). `MapFailureToOpStatus` maps `SessionExpired`/`SessionRevoked` to `Unauthorized`, disabled/suspended to `Forbidden`, `RateLimited` to `RateLimited` (`IdentityHandlers.cs:360-369`). `SignOutAsync` revokes the session and then disconnects that device session (`IdentitySessionService.cs:334-392`).
7. Verified: `SocketSession.ConnectAndNegotiateAsync` is written to be called again on the same instance: it resets `_isNegotiated`/`_isAuthenticated` and uses `ConnectWithResumeAsync` (`client/Nx.Socket/Session/SocketSession.cs:108-155`); `IsNegotiated` is `_isNegotiated && _session.IsConnected` (`:94`). `SocketSession` has no public disconnect; `DisconnectCoreAsync` is private (`:247-255`). `SubscribeSessionRevoked` and `SubscribeMemberPermissionsChanged` exist (`SocketSession.Identity.cs:228-240`). `AuthenticateSessionAsync` returns `RoleSlugs` and `EffectivePermissions` (`:64-96`).
8. Verified: the sync entry points already exist. `WorkspaceViewModel.InitializeAsync` renders the local store first, then the network (`ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs:744-761`); `LoadNetworkWorkspaceAsync` reloads rooms, quick replies, labels, contacts and re-selects the active room (`:801-836`); the active room is a delta sync from the stored cursor (`SocketWorkspaceSession.cs:172-174`, `SyncRoomAsync(sinceModSeq)`); `SyncWorkspaceAsync` is the manual "sync now" (`:848-852`). `AttachSessionAsync` awaits `InitializeAsync` before it shows the workspace (`AppShellViewModel.cs:266-272`). There is no subscribe packet: the server binds groups when a connection authenticates, so "resubscribe" means "authenticate again".
9. Verified: `System.Security.Cryptography` is forbidden only in `server/` (`tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs:589-613` scans `server/` only). The client already uses it: DPAPI in `app/Nx.Shell/Platform/DesktopScopeKeyStore.cs:28-34`, and the package `System.Security.Cryptography.ProtectedData` is quarantined to `Nx.Shell` (`LayerDependencyTests.cs:79`). The database key store is the precedent for the vault: DPAPI on Windows, an owner-only file elsewhere (`ui/Nx.UI.Storage/LocalStore/FileScopeKeyStore.cs:65-96`). `ShellApplication` is shared by all heads (`ShellApplication.cs:51`), so mobile already uses that file store inside the app sandbox.
10. Verified: CI runs on `ubuntu-latest` and `windows-latest` only (`.github/workflows/ci.yml:41`) and lists every test project by path (`:81-91`). There is no macOS runner.
11. Verified: architecture rules that the new project must satisfy (`LayerDependencyTests.cs`): layer map `client → contracts, client` (`:27`); `s_allowedClientReferences` (`:51-65`, an unregistered client project is a violation of `ClientProjects_RespectMvvmAndHeadDag`, `:234`); every production project must be a `ProjectReference` of `Nx.Architecture.Tests.csproj` (`:91-124`); client interfaces must live in a namespace ending `.Abstractions` (`:529-557`); `[LoggerMessage]` only in `<Project>/Internal/Logging.cs` (`:633-700`). No file under `client/`, `app/`, `ui/` or `wasm/` uses `ILogger` or `[LoggerMessage]` today.
12. Verified: optional session capabilities are probed with `is`, not added to `IWorkspaceSession`: `if (this.ActiveWorkspace.Session is IPushRegistrationWorkspaceSession push)` (`AppShellViewModel.cs:386`), tested with `Substitute.For<IWorkspaceSession, IPushRegistrationWorkspaceSession>()` (`tests/app/Nx.UI.Tests/PushRegistrationSignOutTests.cs:66`). Hand-written implementers that would break if `IWorkspaceSession` or `IServerConnectionGateway` grew: `ShowcaseWorkspaceSession`, `ShowcaseServerConnectionGateway`, `SettingsViewModelTests.cs:464`, `ChooseServerViewModelTests.cs:117`.
13. Verified: sizes. `SocketSession` is 2,291 lines in 10 partial files; `SocketWorkspaceSession` is 2,239 lines in 10 partial files; `AdminSession.cs` 654; `ServerConnectionGateway.cs` 256; `AppShellViewModel.cs` 764; `WorkspaceViewModel.cs` 1,093. This prompt does not split them.
14. Verified: `MustChangePassword` is returned by the gateway (`ServerConnectionGateway.cs:204`) and never acted on by any view model (`git grep MustChangePassword -- ui app` shows only the gateway and the record).
- Suspected: after the socket drops, a second `ConnectAndNegotiateAsync` on the same `SocketSession` reconnects, and push subscriptions made before the drop still fire. The code intends it (Finding 7) but Nalix.SDK 14.4.3 source is not in this repository. Check: the integration test of Task 5. If it cannot pass, stop and open a blocker issue; do not design a socket swap.
- Suspected: Nalix `TransportOptions.AutoReconnectEnabled` exists (`.agents/skills/nalix-core/reference/client-lifecycle.md` lists it) and its default is unknown. If the SDK reconnected by itself, `IsNegotiated` would turn true again without `WireHello`. Check and fix: Task 4 sets it to `false` explicitly.
- Suspected: the `MutationResult` of `SignOutSession` may never arrive because the server disconnects the session inside the handler (Finding 6). Handled by the 3 s bound and the revoked signal in Tasks 2 and 4; no check needed.
- Suspected: `PushRegistrationCoordinator` started before the first authentication (offline start) retries by itself. Check: read `app/Nx.Shell/Push/PushRegistrationCoordinator.cs`; if it does not retry, report it in the PR body as a follow-up — do not change it here.

## Tasks

1. **Create `client/Nx.Client.Sessions/Nx.Client.Sessions.csproj`** (`Microsoft.NET.Sdk`, no packages; `ProjectReference`: `..\..\contracts\Nx.Contracts.Common\Nx.Contracts.Common.csproj`, `..\..\contracts\Nx.Contracts.Identity\Nx.Contracts.Identity.csproj`; `<InternalsVisibleTo Include="Nx.Client.Sessions.Tests" />`). It must not reference `Nx.Socket`, any `Nx.UI.*`, Avalonia, a browser API, or `Microsoft.Extensions.Logging`. Types (root namespace `Nx.Client.Sessions`, interfaces in `Nx.Client.Sessions.Abstractions`):
   - `Abstractions/ISessionTokenVault.cs`:
     ```csharp
     public interface ISessionTokenVault
     {
         ValueTask<SessionVaultEntry?> ReadAsync(SessionVaultKey key, CancellationToken ct = default);
         ValueTask<SessionVaultEntry?> ReadMostRecentAsync(CancellationToken ct = default);   // highest LastUsedAtUnixMs
         ValueTask WriteAsync(SessionVaultEntry entry, CancellationToken ct = default);       // insert or replace by entry.Key
         ValueTask DeleteAsync(SessionVaultKey key, CancellationToken ct = default);          // no-op when absent
         ValueTask<Guid> GetOrCreateDeviceIdAsync(CancellationToken ct = default);            // one id per installation, created once
     }
     ```
   - `Abstractions/ISessionTransport.cs` — one long-lived connection to one pinned server:
     ```csharp
     public interface ISessionTransport
     {
         bool IsConnected { get; }
         Task<TransportConnectStatus> ConnectAsync(CancellationToken ct = default);           // connect with the pinned key + WireHello
         Task<SessionAuthReply> SignInWithPasswordAsync(string organizationSlug, string email, string password, Guid deviceId, string deviceName, CancellationToken ct = default);
         Task<SessionAuthReply> AuthenticateAsync(string sessionToken, Guid deviceId, CancellationToken ct = default);
         Task<OpStatus> SignOutAsync(CancellationToken ct = default);                         // SignOutSession, AllDevices = false
         IDisposable SubscribeRevoked(Action<SessionRevokeReason> callback);
     }
     ```
   - `SessionVaultKey` — `readonly record struct (string ServerPublicKeyHex, string OrganizationSlug, Guid MemberId)` with a static `Create` that trims and lower-cases (invariant) the first two.
   - `SessionVaultEntry` — `sealed record` with `SessionVaultKey Key`, `string HostKey`, `string WebSocketUrl`, `Guid OrganizationId`, `string DisplayName`, `string Email`, `string Token`, `long LastUsedAtUnixMs`. Nothing else is ever stored: no password, no permission list.
   - `SessionAuthReply` — `readonly record struct (OpStatus Status, IdentityAuthFailure Failure, string SessionToken, Guid OrganizationId, Guid MemberId, Guid DeviceSessionId, string DisplayName, string[] RoleSlugs, string[] EffectivePermissions, bool MustChangePassword)`. For a resume, `SessionToken` is the rotated token and is empty on the overlap branch.
   - `SessionVaultEntry` and `SessionAuthReply` each override `ToString()` so it never contains the token (print the type name and `MemberId` only).
   - `SessionPrincipal` — `sealed record (Guid OrganizationId, Guid MemberId, Guid DeviceSessionId, string DisplayName, IReadOnlyList<string> RoleSlugs, IReadOnlyList<string> EffectivePermissions)`.
   - `SessionServer` — `sealed record (string ServerPublicKeyHex, string HostKey, string WebSocketUrl)`.
   - Enums: `TransportConnectStatus { Connected = 0, Unreachable = 1, VersionMismatch = 2 }`, `SessionState { SignedOut = 0, Connected = 1, Reconnecting = 2 }`, `SessionEndReason { Revoked = 0, Rejected = 1 }`, `SessionSignInStatus { SignedIn = 0, Rejected = 1, Unreachable = 2, UpdateRequired = 3, ServerBusy = 4 }`; `SessionSignInResult` — `readonly record struct (SessionSignInStatus Status, IdentityAuthFailure Failure, bool MustChangePassword)`.
   - `ReconnectBackoff` — static, pure: `public static TimeSpan DelayFor(int attempt, double jitterSample)` = `min(30 s, 1 s × 2^attempt) × (0.8 + 0.4 × jitterSample)`, `attempt` clamped to `0..5`, `jitterSample` clamped to `[0, 1]`. With `jitterSample = 0.5` the schedule is exactly 1, 2, 4, 8, 16, 30, 30 … seconds. `public static readonly TimeSpan MonitorInterval = TimeSpan.FromSeconds(3);`
   - `InMemorySessionTokenVault : ISessionTokenVault` — process-lifetime, thread-safe; used by tests and as the gateway default when no vault is supplied.

2. **`client/Nx.Client.Sessions/SessionLifecycle.cs`** — the state machine:
   ```csharp
   public sealed class SessionLifecycle : IAsyncDisposable
   {
       public SessionLifecycle(ISessionTransport transport, ISessionTokenVault vault, SessionServer server, TimeProvider time, Func<double>? jitterSample = null);
       public SessionState State { get; }                       // starts SignedOut
       public SessionPrincipal? Principal { get; }
       public event Action<SessionState>? StateChanged;         // raised only when the value changes
       public event Action<SessionPrincipal>? Authenticated;    // after every successful sign-in, restore and reconnect
       public event Action<SessionEndReason>? Ended;            // at most once; never for an explicit sign-out
       public Task<SessionSignInResult> SignInAsync(string organizationSlug, string email, string password, string deviceName, CancellationToken ct = default);
       public void Resume(SessionVaultEntry entry);             // offline-first start
       public Task SignOutAsync(CancellationToken ct = default);
       public ValueTask DisposeAsync();
   }
   ```
   `jitterSample` defaults to `Random.Shared.NextDouble`. One `SemaphoreSlim(1, 1)` serializes sign-in, each restore attempt, the revoked handler and sign-out. A "transport failure" is any exception except `OperationCanceledException` and `OutOfMemoryException`. A "transient status" is `OpStatus.RateLimited`, `Unavailable` or `Fault`. Every delay is `Task.Delay(delay, time, ct)`. Background work never lets an exception escape (same shape as `AdminSession.RunTrackedAsync`, `AdminSession.cs:630-645`). Rules:
   - **R1 sign-in.** `ConnectAsync`: `VersionMismatch` → `UpdateRequired`; `Unreachable` or a transport failure → `Unreachable`. Then `deviceId = vault.GetOrCreateDeviceIdAsync()` and `SignInWithPasswordAsync`: transport failure → `Unreachable`; transient status → `ServerBusy`; any other non-`Ok` → `Rejected` with the reply's `Failure`. On `Ok`: if `SessionToken` is not empty, `vault.WriteAsync` an entry built from `server`, the trimmed slug and email, the reply and `time.GetUtcNow()`; set `Principal`; `State = Connected`; raise `Authenticated`; start the loop. The password is never kept in a field.
   - **R2 resume.** `Resume(entry)` remembers `entry.Key`, sets `State = Reconnecting` and starts the loop with an immediate first attempt. It does no I/O itself and never throws.
   - **R3 one restore attempt.** (a) `vault.ReadAsync(key)` — always re-read; `null` → the session ends (`Rejected`), nothing to delete. (b) `ConnectAsync`: anything but `Connected`, or a transport failure → *unreachable*, vault untouched. (c) `AuthenticateAsync(entry.Token, deviceId)`: transport failure or transient status → *unreachable*, vault untouched. (d) `Ok` with a non-empty `SessionToken` → `vault.WriteAsync(entry with { Token = reply.SessionToken, DisplayName = reply.DisplayName, LastUsedAtUnixMs = now })`. (e) `Ok` with an **empty** `SessionToken` → the vault is **not written at all**; the stored token stays. (f) any other status → `vault.DeleteAsync(key)`, the session ends (`Rejected`).
   - **R4 loop.** While `State == Connected`: if `transport.IsConnected`, wait `ReconnectBackoff.MonitorInterval` and check again; otherwise `State = Reconnecting`, `attempt = 0`. While `State == Reconnecting`: run R3 at once; restored → `Principal` updated, `State = Connected`, raise `Authenticated`, `attempt = 0`; unreachable → wait `ReconnectBackoff.DelayFor(attempt++, jitterSample())` and try again; ended → `State = SignedOut`, raise `Ended(Rejected)`, loop exits.
   - **R5 revoked.** The constructor subscribes `transport.SubscribeRevoked` once. On a push while a sign-out is in progress: complete the sign-out signal (R6) and do nothing else. Otherwise, if `State != SignedOut`: `vault.DeleteAsync(key)`, `State = SignedOut`, raise `Ended(Revoked)`, loop exits. No packet is sent.
   - **R6 explicit sign-out.** If `State == SignedOut`, return. If `transport.IsConnected`, call `transport.SignOutAsync` and wait for whichever comes first: its completion or the revoked signal of R5; a transport failure or a non-`Ok` status is ignored (observe the task so nothing is unobserved). Then **always** `vault.DeleteAsync(key)`, `State = SignedOut`, loop exits. `Ended` is not raised. The method never throws except `OperationCanceledException` from `ct`.
   - **R7.** `Ended` is raised at most once per instance. `DisposeAsync` stops the loop and disposes the revoked subscription; it sends nothing and never touches the vault.

3. **Tests — new project `tests/client/Nx.Client.Sessions.Tests/Nx.Client.Sessions.Tests.csproj`** (copy the package list of `tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj` without `NSubstitute`; one `ProjectReference` to `Nx.Client.Sessions`). Hand-written fakes in the test project: `FakeSessionTransport` (scripted queues of connect results and replies, call counters, `IsConnected` setter, `RaiseRevoked`, optional never-completing sign-out) and `RecordingVault` (wraps `InMemorySessionTokenVault`, counts `WriteAsync`/`DeleteAsync`). Time is `FakeTimeProvider`; `jitterSample` is `() => 0.5`. No socket, no real delay, no `Thread.Sleep`. Required tests in `SessionLifecycleTests`:
   - `SignIn_Ok_StoresTokenAndBecomesConnected`
   - `SignIn_UsesTheVaultDeviceId_AndTheSameIdOnRestore`
   - `SignIn_Rejected_StoresNothing` (asserts `Failure` is passed through)
   - `SignIn_TransportFailure_ReturnsUnreachable`
   - `SignIn_VersionMismatch_ReturnsUpdateRequired`
   - `SignIn_TransientStatus_ReturnsServerBusy`
   - `Resume_Restored_WritesRotatedTokenAndRaisesAuthenticated`
   - `Resume_RereadsVaultBeforeEveryAttempt` (the token sent on attempt 2 is the one written to the vault between attempts)
   - `Resume_OverlapReplyWithEmptyToken_KeepsStoredTokenAndDoesNotWrite`
   - `Resume_TransportFailure_KeepsTokenAndRetries`
   - `Resume_TransientStatus_KeepsToken`
   - `Resume_ServerRejects_DeletesOnlyThatEntryAndRaisesEndedRejected` (a second entry of another server stays)
   - `Resume_EntryMissing_RaisesEndedRejected`
   - `Reconnect_BackoffSchedule_Is1_2_4_8_16_30_30Seconds` (advance the fake clock; assert the attempt count after each step)
   - `Reconnect_ConnectionDrop_GoesReconnectingThenConnected_AndRaisesAuthenticatedAgain`
   - `Reconnect_Success_ResetsBackoff`
   - `Revoked_DeletesTokenRaisesEndedRevokedAndSendsNoSignOut`
   - `Ended_IsRaisedOnlyOnce_WhenRevokedAndRejectedRace`
   - `SignOut_SendsSignOutThenDeletesToken_AndDoesNotRaiseEnded`
   - `SignOut_Offline_DeletesTokenWithoutCallingTransport`
   - `SignOut_TransportThrows_StillDeletesToken`
   - `SignOut_CompletesWhenRevokedPushArrivesBeforeTheReply`
   - `Dispose_StopsLoop_AndKeepsToken`

   And in `ReconnectBackoffTests`: `DelayFor_JitterBounds_Are80To120Percent`, `DelayFor_CapsAt30Seconds`; in `TokenRedactionTests`: `VaultEntryAndAuthReply_ToString_NeverContainTheToken`.

4. **`client/Nx.Socket`** (no other file in the project changes):
   - `Abstractions/IIdentitySocketClient.cs`: add `Task<OpStatus> SignOutSessionAsync(bool allDevices = false, CancellationToken ct = default);` with an XML summary.
   - `Session/SocketSession.Identity.cs`: implement it with a pooled `SignOutSession` packet filled by a new `internal static void PopulateSignOutSession(SignOutSession packet, bool allDevices)` and `RequestAsync<MutationResult>(packet, 3_000, ct)` (3 s, not `DefaultRequestTimeoutMs`); return `reply.Status`.
   - `Session/SocketSession.cs`: in the `TransportOptions` initializer (`:68-82`) add `AutoReconnectEnabled = false,`. If Nalix.SDK 14.4.3 has no such property the build fails with `CS0117`: remove the line and say so in the PR body. Add `internal Task DropConnectionAsync() => this.DisconnectCoreAsync();` with an XML summary "Test hook: closes the transport without disposing the session."
   - `tests/client/Nx.Socket.Tests/SocketSessionIdentityTests.cs`: add `SignOutSessionAsync_SendsAllDevicesFlagOnSignOutOpcode` (same pattern as `DeleteCustomRoleAsync_SendsSlugAndReturnsStatus`: `SignOutSession.StaticOpCode == IdentityOpCode.SignOutSession`, the flag survives `Serialize`/`Deserialize` for `true` and `false`) and `SignOutSessionAsync_DisposedSession_Throws`.

5. **Reconnect proof against the real host** — `tests/server/Nx.Host.Tests/IdentityWebSocketIntegrationTests.cs`, new test `ReconnectOnSameSocketSession_ReauthenticatesAndKeepsPushSubscriptions`, modelled on `AdminRevokeDeviceSession_SendsSessionRevokedPushAndDisconnectsTarget` (`:226`): `target` signs in with a fixed `deviceId` and keeps the token; subscribe `target.SubscribeSessionRevoked` **before** the drop; `await target.DropConnectionAsync()`; assert `target.IsNegotiated == false`; on the **same** instance `ConnectAndNegotiateAsync()` is OK and `AuthenticateSessionAsync(token, deviceId)` is OK with a non-empty rotated token different from the first; then an `admin` session revokes the target's device session and the callback registered before the drop receives `SessionRevokeReason.AdminRevoked` within 5 s. If this test cannot be made to pass, stop: open a `blocked` issue with the failure output. Do not replace the design.

6. **Vault implementation in `app/Nx.Shell`:**
   - `ui/Nx.UI.Core/Storage/ClientStoragePaths.cs`: add `public static string SessionVaultFilePath => Path.Combine(AppDataRootDirectory, "sessions.bin");` with an XML summary.
   - `app/Nx.Shell/Serialization/SessionVaultJsonContext.cs`: `internal sealed record SessionVaultFile(Guid DeviceId, List<SessionVaultEntry> Entries)` and a source-generated `JsonSerializerContext` for it (no reflection).
   - `app/Nx.Shell/Platform/FileSessionTokenVault.cs`: `public sealed class FileSessionTokenVault : ISessionTokenVault` with constructor `(string? filePath = null, Func<byte[], byte[]>? protect = null, Func<byte[], byte[]>? unprotect = null)`. One file holds the device id and every entry. Write: serialize to UTF-8, apply `protect`, write `<path>.tmp` then `File.Move(overwrite: true)`; on non-Windows create the directory `0700` and the file `0600` exactly as `FileScopeKeyStore.cs:65-96` does; zero the plaintext buffer with `CryptographicOperations.ZeroMemory`. Read: a missing, unreadable or corrupt file (`CryptographicException`, `JsonException`, `IOException`) is an empty vault — never an exception to the caller, never a log line. All operations run under one `System.Threading.Lock` with synchronous file I/O (the file is a few hundred bytes) and return completed `ValueTask`s, so the class owns nothing disposable.
   - `app/Nx.Shell/Platform/DesktopSessionTokenVault.cs`: `public static FileSessionTokenVault Create()`, a copy of the shape of `DesktopScopeKeyStore.cs`: on Windows `ProtectedData.Protect/Unprotect(…, entropy: "Nx.session.vault.v1"u8, DataProtectionScope.CurrentUser)`; elsewhere no transform (owner-only file). XML summary states: Windows = DPAPI; macOS, Linux, Android, iOS = owner-only file under the per-user application data directory, weaker than an OS keychain, same protection as the database key (`db.key`).
   - `app/Nx.Shell/Platform/SessionVaultHost.cs`: `public static class SessionVaultHost { public static ISessionTokenVault? Vault { get; set; } }` (same pattern as `ShowcaseHost`), XML summary: "A platform head sets this before the shell starts to supply an OS keychain/keystore vault; `null` uses `DesktopSessionTokenVault.Create()`." No head sets it in this prompt.
   - `app/Nx.Shell/Nx.Shell.csproj`: add `<ProjectReference Include="..\..\client\Nx.Client.Sessions\Nx.Client.Sessions.csproj" />`.

7. **`app/Nx.Shell/Services/SocketSessionTransport.cs`** — `internal sealed class SocketSessionTransport(ISocketSession socket) : ISessionTransport`: `IsConnected => socket.IsNegotiated`; `ConnectAsync` maps `WireHelloStatus.Ok` → `Connected`, `VersionMismatch` → `VersionMismatch`, anything else → `Unreachable`; the two auth calls map `SignInWithPasswordOutcome` / `SessionAuthOutcome` to `SessionAuthReply` (`RotatedSessionToken` → `SessionToken`, null arrays → empty); `SignOutAsync` → `socket.SignOutSessionAsync(false, ct)`; `SubscribeRevoked` → `socket.SubscribeSessionRevoked`. It never disposes the socket.

8. **`SocketWorkspaceSession`:**
   - New `app/Nx.Shell/Services/SocketWorkspaceSession.Connection.cs`: `public sealed partial class SocketWorkspaceSession : ISessionConnectionWorkspaceSession` holding `private SessionLifecycle? _lifecycle;`. `ConnectionState` maps `SessionState.Connected → Connected`, `Reconnecting → Reconnecting`, `SignedOut → SignedOut`, and is `Connected` when `_lifecycle` is `null`. `private void AttachLifecycle(SessionLifecycle? lifecycle)` subscribes `StateChanged` (raise `ConnectionStateChanged`), `Ended` (raise `SessionEnded`) and `Authenticated` (`this.Account = this.Account with { DisplayName = principal.DisplayName, EffectivePermissions = new HashSet<string>(principal.EffectivePermissions, StringComparer.OrdinalIgnoreCase) };` then `this.OnMemberPermissionsPush([.. principal.EffectivePermissions]);`). `public Task SignOutAsync(CancellationToken ct = default)` → `_lifecycle?.SignOutAsync(ct) ?? Task.CompletedTask`. `private async ValueTask DetachLifecycleAsync()` unsubscribes and disposes the lifecycle.
   - `app/Nx.Shell/Services/SocketWorkspaceSession.cs` — exactly three edits: add the last constructor parameter `SessionLifecycle? lifecycle = null`; add `this.AttachLifecycle(lifecycle);` as the last statement of the constructor; add `await this.DetachLifecycleAsync().ConfigureAwait(false);` in `DisposeAsync` directly before `await _socket.DisposeAsync()` (`:511`). Plus the `using Nx.Client.Sessions;` directive.

9. **`ui/Nx.UI.Core`** (new files; `IWorkspaceSession` and `IServerConnectionGateway` are not changed, Finding 12):
   - `Models/WorkspaceConnectionState.cs`: `public enum WorkspaceConnectionState { Connected = 0, Reconnecting = 1, SignedOut = 2 }`.
   - `Abstractions/ISessionConnectionWorkspaceSession.cs`: `WorkspaceConnectionState ConnectionState { get; }`, `event Action<WorkspaceConnectionState>? ConnectionStateChanged;`, `event Action? SessionEnded;` (the server ended the session; carries no reason), `Task SignOutAsync(CancellationToken ct = default);` (tells the server, then deletes only the token; never deletes local data).
   - `Abstractions/ISessionRestoreGateway.cs`: `Task<IWorkspaceSession?> RestoreLastSessionAsync(CancellationToken ct = default);` — returns the last-used account's session without waiting for the network, or `null`.
   - Strings, appended to both resx files and as typed properties at the end of `LocalizationService.Strings.cs`: `ConnectionReconnecting` = "Đang kết nối lại…" / "Reconnecting…"; `SessionEndedTitle` = "Phiên đăng nhập đã kết thúc" / "Your session has ended"; `SessionEndedMessage` = "Vui lòng đăng nhập lại để tiếp tục." / "Please sign in again to continue."

10. **`ServerConnectionGateway`** (`: IServerConnectionGateway, ISessionRestoreGateway`): new optional 5th constructor parameter `ISessionTokenVault? sessionVault = null` (`_vault = sessionVault ?? new InMemorySessionTokenVault()`).
    - `SignInWithPasswordAsync`: keep the signature and the outcome mapping. Build the `SocketSession` as today, then `SessionLifecycle lifecycle = new(new SocketSessionTransport(session), _vault, new SessionServer(server.ServerPublicKeyHex, server.HostKey, server.WebSocketUrl), _time);` and call `lifecycle.SignInAsync(organizationSlug, email, password, Environment.MachineName, ct)` instead of the direct `session.ConnectAndNegotiateAsync` / `session.SignInWithPasswordAsync` calls (`:160-172`). `SignedIn` → build the descriptor from `lifecycle.Principal` exactly as lines 182-193 do and pass `lifecycle: lifecycle` to `SocketWorkspaceSession`; `Rejected` → `new PasswordSignInOutcome(false, failure == None ? InvalidRequest : failure, null, result.MustChangePassword)`; `Unreachable`, `UpdateRequired`, `ServerBusy` → `new PasswordSignInOutcome(false, IdentityAuthFailure.InvalidRequest, null)` (today's behaviour, `:163`, `:208`). On every failure path dispose the lifecycle, the socket and the local store. The line `Guid.CreateVersion7()` at `:170` is gone: the device id comes from the vault.
    - `RestoreLastSessionAsync`: (1) `entry = await _vault.ReadMostRecentAsync(ct)`; `null` → return `null`. (2) `pinned = await _knownHosts.GetAsync(entry.HostKey, ct)`; if `null` or `pinned.PublicKeyHex` differs from `entry.Key.ServerPublicKeyHex` (ordinal, ignore case) → `await _vault.DeleteAsync(entry.Key, ct)` and return `null` — never connect to a host that is not pinned with the same key. (3) Build `PinnedServerEndpoint` from `pinned`, the `ServerAccountDescriptor` from the entry (`ScopeKey = ServerScopeKey.Compute(entry.HostKey, entry.OrganizationId, entry.Key.MemberId)`, `OrganizationName`/`OrganizationSlug` = the slug, `EffectivePermissions` empty = fail closed until authenticated), a `SocketSession` with `ServerPublicKeyHex = pinned.PublicKeyHex` and `AllowTofuProbe = false`, the local store via `OpenLocalStoreAsync`, the lifecycle and the `SocketWorkspaceSession`. (4) Call `lifecycle.Resume(entry)` **after** the workspace session is constructed, and return it. No network call is awaited in this method. Any exception other than `OperationCanceledException` → dispose what was built and return `null`; the vault entry is **not** deleted on an exception.

11. **View models:**
    - New `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.Connection.cs`: `[ObservableProperty] public partial bool IsReconnecting { get; set; }`; `private void AttachConnection()` (if `_session is ISessionConnectionWorkspaceSession connection`: keep it, subscribe `ConnectionStateChanged`, set `IsReconnecting` from the current state); `private void DetachConnection()`; `private bool IsSessionOnline` (true when there is no connection capability or its state is `Connected`); the handler posts to `_dispatcher` and there sets `IsReconnecting = state == WorkspaceConnectionState.Reconnecting` and, when `state == Connected`, starts `ResyncAfterReconnectAsync()`; `ResyncAfterReconnectAsync` is single-flight (an `Interlocked` flag), calls `this.LoadNetworkWorkspaceAsync(true, CancellationToken.None)` and swallows every exception except `OperationCanceledException`.
    - `WorkspaceViewModel.cs` — exactly three edits: `this.AttachConnection();` as the last statement of the constructor; `this.DetachConnection();` in `DisposeAsync` before the first `-=` (`:1005`); in `InitializeAsync` (`:744-761`) directly after the `RenderCachedWorkspaceAsync` line add `if (!this.IsSessionOnline) { return; }`.
    - `ChooseServerViewModel.cs`: add `public void ShowSessionEndedNotice()` that sets `HasError = true`, `ErrorTitle = _loc.Get("SessionEndedTitle")`, `ErrorMessage = _loc.Get("SessionEndedMessage")`.
    - `AppShellViewModel.cs`: store the gateway in a field. Move the body of `SignOutActiveScopeAsync` after the null check (`:381-423`) into `private async Task RemoveScopeAsync(string scopeKey, bool endedByServer)`. Explicit sign-out (`endedByServer == false`): `UnregisterPushAsync` as today, then `if (session is ISessionConnectionWorkspaceSession connection) { await connection.SignOutAsync().ConfigureAwait(true); }`, then dispose. Ended by server (`true`): no push unregister and no `SignOutAsync`; dispose; after the choose-server screen is shown call `this.ChooseServer.ShowSessionEndedNotice()`. In `AttachSessionAsync`, when the session is an `ISessionConnectionWorkspaceSession`, subscribe `SessionEnded` with a handler that posts to `_dispatcher` and runs `RemoveScopeAsync(scopeKey, endedByServer: true)` only if `_scopes[scopeKey].Session` is still that same session object. Add `public async Task RestoreLastSessionAsync(CancellationToken ct = default)`: return when the gateway is not an `ISessionRestoreGateway` or `_scopes.Count > 0`; `session = await restore.RestoreLastSessionAsync(ct)`; when not `null`, `await this.AttachSessionAsync(session)`; it catches every exception except `OperationCanceledException` (disposing the session if attach failed) and never throws.
    - Neither `RemoveScopeAsync` path may delete a file, a database, a key or a cache: the only persistent thing removed is the vault entry, inside `SessionLifecycle`.

12. **View and startup:**
    - `ui/Nx.UI.Components/Views/WorkspaceView.axaml`: as the last child of the root `<Grid>` (after `PhotoViewerView`, `:1229`) add a `Border` named `ReconnectingBanner`, `IsVisible="{Binding ActiveWorkspace.IsReconnecting, FallbackValue=False}"`, `IsHitTestVisible="False"`, `HorizontalAlignment="Center"`, `VerticalAlignment="Top"`, `Margin="0,8,0,0"`, `Padding="12,6"`, `CornerRadius="999"`, `Background="{DynamicResource Nx.SurfacePill}"`, containing one `TextBlock` with `Text="{Binding L.ConnectionReconnecting}"`, `FontSize="12"`, `Foreground="{DynamicResource Nx.TextMuted}"`. Neutral colours only: no error or warning brush, no icon.
    - `app/Nx.Shell/ShellApplication.cs`: `ISessionTokenVault vault = SessionVaultHost.Vault ?? DesktopSessionTokenVault.Create();` and pass `sessionVault: vault` to `ServerConnectionGateway` (`:51`). After the showcase `if` block (`:71-74`) add `else { _ = _shellViewModel.RestoreLastSessionAsync(); }`.

13. **Tests in `tests/app/Nx.UI.Tests`** (new files; add a `ProjectReference` to `Nx.Client.Sessions` in `Nx.UI.Tests.csproj`; temp directories under `Path.GetTempPath()` deleted in `Dispose`):
    - `FileSessionTokenVaultTests`: `WriteThenRead_RoundTripsEntryAndDeviceId`, `DeviceId_IsCreatedOnceAndStable`, `ReadMostRecent_ReturnsHighestLastUsed`, `Delete_RemovesOnlyThatEntry`, `CorruptFile_ReadsAsEmptyVault`, `UnprotectThrows_ReadsAsEmptyVault`, `ProtectHook_IsAppliedToTheWholeFile` (with a reversible test transform, the raw file bytes do not contain the token text), `UnixFileMode_IsOwnerReadWriteOnly` (returns early on Windows).
    - `SocketWorkspaceConnectionTests` (NSubstitute `ISocketSession`, `FakeTimeProvider`, `InMemorySessionTokenVault`): `SignOutAsync_SendsSignOutSessionAndDeletesToken`, `SessionRevokedPush_RaisesSessionEndedAndDeletesToken`, `Reauthenticated_UpdatesOmnichannelPermissions`, `WithoutLifecycle_ConnectionStateIsConnected`.
    - `WorkspaceReconnectTests` (`Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>()`): `Initialize_WhileReconnecting_RendersCacheAndMakesNoNetworkCall` (`LoadRoomsAsync` not received), `ConnectionRestored_RunsNetworkSyncOnce`, `StateReconnecting_SetsIsReconnecting_AndConnectedClearsIt`, `SessionWithoutConnectionCapability_BehavesAsBefore`.
    - `SessionRestoreShellTests` (`ShowcaseShellFactory`-style construction with a fake gateway that also implements `ISessionRestoreGateway`): `RestoreLastSession_NoEntry_StaysOnChooseServer`, `RestoreLastSession_WithSession_AttachesWorkspace`, `RestoreLastSession_GatewayWithoutRestoreCapability_DoesNothing`, `SessionEnded_ShowsChooseServerWithNeutralNotice_AndDoesNotCallSignOut` (asserts `ChooseServer.ErrorTitle == L.SessionEndedTitle`), `ExplicitSignOut_UnregistersPush_ThenSignsOut_ThenDisposes` (`Received.InOrder`).
    - No existing test may be changed except to add the new optional constructor argument where the compiler requires it.

14. **Project plumbing:**
    - `tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj`: add a `ProjectReference` to `client/Nx.Client.Sessions`.
    - `LayerDependencyTests.cs` `s_allowedClientReferences`: add `["Nx.Client.Sessions"] = []`; change `["Nx.Shell"]` to `["Nx.Socket", "Nx.Client.Sessions", "Nx.UI.Core", "Nx.UI.Storage", "Nx.UI.ViewModels", "Nx.UI.Components"]`. Add the fact `SessionsProject_StaysFreeOfTransportAndUi`: the `.csproj` of `Nx.Client.Sessions` has no `PackageReference` and its project references are exactly the two contracts projects; no `*.cs` under `client/Nx.Client.Sessions` contains `Nalix`, `Avalonia`, `Microsoft.JSInterop` or `ILogger`.
    - `Nx.sln`: add the production project only (`dotnet sln Nx.sln add --solution-folder client client/Nx.Client.Sessions/Nx.Client.Sessions.csproj`, then check the diff adds nothing else); the test project is **not** added — `Nx.sln` holds production projects only. `app/Nx.Desktop.slnx` and `app/Nx.Mobile.slnx`: add `../client/Nx.Client.Sessions/Nx.Client.Sessions.csproj` next to the `Nx.Socket` line. `tests/Nx.Tests.slnx`: add the project to `/client/` and `client/Nx.Client.Sessions.Tests/Nx.Client.Sessions.Tests.csproj` next to `Nx.Socket.Tests`.
    - `.github/workflows/ci.yml`: after the `Nx.Socket.Tests` line (`:88`) add `dotnet test tests/client/Nx.Client.Sessions.Tests/Nx.Client.Sessions.Tests.csproj -c Release --verbosity minimal`. Nothing else in the workflow changes.
    - Docs: `AGENTS.md` Repository Layout — `client/` bullet becomes `Nx.{Socket,Client.Sessions}` and the `tests/` bullet gains `client/Nx.Client.Sessions.Tests`. `.agents/skills/avalonia-client/SKILL.md` layout block and `reference/solution-layout-and-mvvm.md`: add the line `client/Nx.Client.Sessions   session lifecycle state machine (sign-in, restore with rotation, reconnect, revocation, sign-out) behind ISessionTokenVault / ISessionTransport; no Nalix, no Avalonia`, and replace the "No secrets in plain files" bullet's parenthesis with "(Windows DPAPI today; macOS/Linux/mobile use an owner-only file until the keychain follow-up)". Change nothing else.

15. **Manual run** (paste the result in the PR body; if no display or no server is available, say so and do not claim it): sign in, quit, start again → the workspace opens without a password; stop the server → "Đang kết nối lại…" appears, start it → it disappears and new messages arrive; revoke the device session from the portal → the sign-in screen with the neutral notice; sign out → `sessions.bin` no longer holds the entry and `scopes/<scopeKey>/workspace.db` is still there.

## Constraints

- No change under `contracts/` or `server/`, no new packet, no `WireProtocol.Version` bump (`nalix-core`, `do-not-do`). Every packet used already exists: `SignInWithPassword`, `AuthenticateSession` (`0x1004`), `SignOutSession` (`0x1006`), `SessionRevoked` (`0x1200`), `MemberPermissionsChanged` (`0x1202`). If something is missing, list it under follow-up in the PR; do not add a speculative contract.
- Token handling (`identity-and-deployment`, `do-not-do`): the password is never stored; the token is never logged, never put in an exception message, an event argument, a `ToString()`, a file other than the vault, or a test fixture that looks real. This prompt adds **no** logging at all (no `ILogger`, no `[LoggerMessage]`, Finding 11); if logging were ever added it must be `Internal/Logging.cs` with ids only.
- `System.Security.Cryptography` is allowed in client code and forbidden only in `server/` (Finding 9). `ProtectedData` stays in `app/Nx.Shell` (package quarantine); `Nx.Client.Sessions` uses no cryptography.
- Sign-out and session end delete only the vault entry. `workspace.db`, `db.key`, the media cache, drafts, `known_hosts.json`, `preferences.json` and the push device id are never deleted (owner rule, prompt 5; `avalonia-client`).
- Pinning (`nalix-core`, `do-not-do`): restore and reconnect always use the pinned key with `AllowTofuProbe = false`; a vault entry whose host is not pinned with the same key is discarded without connecting. No TOFU prompt, no "connect anyway".
- After every new transport connection the order is `WireHello` → `AuthenticateSession`; a resumed Nalix connection is never treated as authenticated (`nalix-core`).
- The UI thread only renders: lifecycle events arrive on background threads and reach view models through `IUIDispatcher.Post` (`avalonia-client`). `Nx.UI.ViewModels` references neither `Nx.Client.Sessions` nor `Nx.Socket`.
- C# 14 / Native AOT discipline (`csharp-aot`, `do-not-do`): 2-line PPN Systems Apache-2.0 header on every new file, explicit types (no `var`), `this.` on instance members, source-generated JSON only, `TimeProvider` for every time read and delay, `Guid.CreateVersion7()` for new ids, interfaces only in `*.Abstractions` namespaces, no type name prefixed with `Nx`, warnings as errors, no `NoWarn`.
- Localization: every user-visible string is in both resx files (`vi-VN` and `en-US`) and names no technical term; the reconnect and session-ended texts state no reason.
- Tests use `FakeTimeProvider` and fakes; no wall-clock sleep, no fixed port, no real network in unit tests (`testing`). The only test that opens a socket is the in-process host test of Task 5.
- Plausible wrong fixes: (a) writing the rotated token whenever the reply is OK — the overlap reply carries an empty token and would erase the stored one; (b) clearing the vault when the connection fails or times out — one offline start would sign the user out; (c) rotating from a token kept in memory instead of re-reading the vault; (d) a new random device id per launch — the server answers `SessionRevoked`; (e) creating a new `SocketSession` per reconnect and swapping it into `SocketWorkspaceSession` — ten subscriptions, the transfer service and push registration hold the old one; (f) adding the new members to `IWorkspaceSession` or `IServerConnectionGateway` — breaks the showcase and four test fakes; (g) deleting the scope folder on sign-out "to be safe"; (h) extracting or editing `AdminSession` in this PR.
- Stay strictly inside `Declared paths`; any required edit outside them (including `wasm/**`, `app/Nx.Android/**`, `app/Nx.iOS/**`, `ui/Nx.UI.Showcase/**`, `Directory.Packages.props`, any omnichannel file listed in the header) is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `client/Nx.Client.Sessions` builds with no `PackageReference`, references only `Nx.Contracts.Common` and `Nx.Contracts.Identity`, and `SessionsProject_StaysFreeOfTransportAndUi`, `ClientProjects_RespectMvvmAndHeadDag`, `AllProductionProjects_AreDiscoveredAndNonMobileNet10ProjectsAreReferenced`, `AllClientInterfaces_LiveStrictlyInAbstractionsNamespaces` and `PackageReferences_StayQuarantinedAndBanForbiddenPackages` pass.
- [ ] All 23 `SessionLifecycleTests`, the two `ReconnectBackoffTests` and `TokenRedactionTests.VaultEntryAndAuthReply_ToString_NeverContainTheToken` named in Task 3 exist and pass; in particular `Resume_OverlapReplyWithEmptyToken_KeepsStoredTokenAndDoesNotWrite` asserts zero `WriteAsync` calls, `Resume_TransportFailure_KeepsTokenAndRetries` asserts zero `DeleteAsync` calls, and `Reconnect_BackoffSchedule_Is1_2_4_8_16_30_30Seconds` asserts the attempt count after each clock step.
- [ ] `SignOutSessionAsync` sends opcode `0x1006` with `AllDevices == false` from the app; `SocketSessionIdentityTests.SignOutSessionAsync_SendsAllDevicesFlagOnSignOutOpcode` passes.
- [ ] `IdentityWebSocketIntegrationTests.ReconnectOnSameSocketSession_ReauthenticatesAndKeepsPushSubscriptions` passes against the in-process host.
- [ ] With a vault entry for a pinned host, `ServerConnectionGateway.RestoreLastSessionAsync` returns a session whose `ConnectionState` is `Reconnecting` before any network call completes; with an entry whose host is not pinned or whose key differs it returns `null`, deletes that entry and opens no socket.
- [ ] `WorkspaceReconnectTests.Initialize_WhileReconnecting_RendersCacheAndMakesNoNetworkCall` and `ConnectionRestored_RunsNetworkSyncOnce` pass; `IsReconnecting` is `true` exactly while the state is `Reconnecting`, and the banner text is "Đang kết nối lại…" (vi-VN) / "Reconnecting…" (en-US).
- [ ] A `SessionRevoked` push and a rejected restore both end with the choose-server screen showing "Phiên đăng nhập đã kết thúc" / "Vui lòng đăng nhập lại để tiếp tục.", the vault entry deleted, no `SignOutSession` sent, and no file under `scopes/` removed (`SessionRestoreShellTests`, `SocketWorkspaceConnectionTests`).
- [ ] Explicit sign-out calls, in order, `UnregisterPushAsync`, `SignOutAsync`, `DisposeAsync` (`ExplicitSignOut_UnregistersPush_ThenSignsOut_ThenDisposes`), and the existing `PushRegistrationSignOutTests.ExplicitSignOut_UnregistersPush_ButDisposeAloneDoesNot` still passes unchanged.
- [ ] `git grep -n "Guid.CreateVersion7()" -- app/Nx.Shell/Services/ServerConnectionGateway.cs` returns nothing; `git grep -nE "ILogger|LoggerMessage" -- client/Nx.Client.Sessions app/Nx.Shell` returns nothing.
- [ ] `git diff --stat origin/master -- contracts server wasm app/Nx.Android app/Nx.iOS ui/Nx.UI.Showcase` is empty, and so is the diff of every omnichannel file listed in the header.
- [ ] `StringsResx_VietnameseAndEnglish_HaveExactKeyAndPlaceholderParity` and `NoUserFacingStringsOrShowcaseData_ContainTechnicalJargon` pass with the three new keys.
- [ ] The PR body reports the Task 15 manual run (or states that it could not be run) and the outcome of each "Suspected" check.
- [ ] All `Verification` build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build client/Nx.Client.Sessions/Nx.Client.Sessions.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/client/Nx.Client.Sessions.Tests/Nx.Client.Sessions.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~IdentityWebSocketIntegrationTests"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
git diff --stat origin/master -- contracts server wasm app/Nx.Android app/Nx.iOS ui/Nx.UI.Showcase
```

## Out of scope

- **Portal migration (named follow-up):** moving `wasm/Nx.Web.ViewModels/Session/AdminSession.cs` onto `Nx.Client.Sessions` (needs a transport-per-attempt adapter, the cross-tab lock as a port, the access gate and must-change-password as portal-side policy). No file under `wasm/` or `tests/wasm/` changes here.
- **OS keychain vaults (named follow-up):** macOS Keychain, Android Keystore / EncryptedSharedPreferences and iOS Keychain implementations of `ISessionTokenVault`, supplied through `SessionVaultHost.Vault`. Not done here because CI has no macOS or iOS runner and Android is build-only, and unverified native interop must not ship from an unattended run. Until then those platforms use the owner-only file.
- Restoring every remembered account at start (only the last-used one is restored), a single-instance guard or cross-process lock for two running copies of the app, and a start-up splash while the vault is read.
- Acting on `MustChangePassword`, `HomeNodeWebSocketUrl` or `RoleSlugs` in the app; an "update required" screen when a reconnect meets `VersionMismatch` (it keeps retrying and keeps the token).
- An outbox that re-sends messages that failed while offline; push re-registration after a reconnect; a foreground/network-change trigger that skips the backoff; mobile background disconnect.
- "Sign out of all devices" in the app (`AllDevices = true`).
- Splitting `SocketSession` (2,291 lines) or `SocketWorkspaceSession` (2,239 lines), or any other refactor of those classes beyond the edits listed in Tasks 4 and 8.
- Any change to `contracts/`, `server/`, satellites, omnichannel files, `Directory.Packages.props`, or package versions.
