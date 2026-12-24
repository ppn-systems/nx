# 560 — A temporary password must be changed before anything else

> **Type:** feat (server, chat app, portal)
> **Scope:** the `MustChangePassword` rule: server gate, resume, the chat app's forced screen, the portal under the gate
> **Depends on:** 555 and 559 (merged). Prompts 556, 562, 563 and 564 run at the same time. Shared files: `AppShellViewModel*.cs` and the rest of `ui/Nx.UI.ViewModels/Shell/` (556, 562), both client resx files, `LocalizationService.Strings.cs` and the Showcase session (563, 564). Line numbers in the findings are of an older master. Keep edits there additive, put new logic in new files, and after a merge of `master` keep both sides.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/Sessions/S2C/AuthenticateSessionReply.cs`
> - `server/Nx.Abstractions/Identity/AuthenticateSessionOutcome.cs`
> - `server/Nx.Application/Identity/SessionResumeFlow.cs`
> - `server/Nx.Application/Identity/MemberAccountService.cs`
> - `server/Nx.Handlers/Middleware/OrganizationScopeMiddleware.cs`
> - `server/Nx.Handlers/Session/`
> - `server/Nx.Handlers/Identity/`
> - `server/Nx.Handlers/Internal/` (only if a reply helper needs a step before the send)
> - `server/Nx.Handlers/Realtime/`
> - `server/Nx.Handlers/Omnichannel/ConnectionRegistryAgentPresence.cs`
> - `server/Nx.Host/Composition/HandlerRegistration.cs`
> - `socket/Nx.Socket/Identity/SessionAuthOutcome.cs`
> - `socket/Nx.Socket/Identity/DeviceSessionSocketClient.cs`
> - `socket/Nx.Socket.Sessions/`
> - `app/Nx.Shell/Services/Connection/SocketSessionTransport.cs`
> - `app/Nx.Shell/Services/Connection/ServerConnectionGateway.cs`
> - `app/Nx.Shell/Services/Session/` (`SocketWorkspaceSession*.cs`, new partial files allowed)
> - `ui/Nx.UI.Core/Abstractions/IAccountWorkspaceSession.cs`
> - `ui/Nx.UI.Core/Models/ServerAccountDescriptor.cs` (only if the flag travels on it)
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Shell/` (new files allowed)
> - `ui/Nx.UI.ViewModels/Settings/PasswordChangeViewModel.cs`
> - `ui/Nx.UI.ViewModels/Onboarding/ChooseServerViewModel.cs` (only if the sign-in path needs it)
> - `ui/Nx.UI.Components/Views/AppShellView.axaml`
> - `ui/Nx.UI.Components/Views/RequiredPasswordView.axaml` (new)
> - `ui/Nx.UI.Components/Views/RequiredPasswordView.axaml.cs` (new)
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.cs`
> - `wasm/Nx.Web.ViewModels/Session/AdminSession.cs`
> - `wasm/Nx.Web.ViewModels/Screens/ChangePasswordScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs`
> - `wasm/Nx.Web/Layout/MainLayout.razor`
> - `wasm/Nx.Web/Resources/Strings.resx`
> - `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/e2e/smoke.mjs` (only if a check there needs it)
> - `tests/contracts/Nx.Contracts.Tests/`
> - `tests/server/Nx.Server.TestDoubles/`
> - `tests/server/Nx.Application.Tests/`
> - `tests/server/Nx.Host.Tests/`
> - `tests/socket/Nx.Socket.Tests/`
> - `tests/socket/Nx.Socket.Sessions.Tests/`
> - `tests/app/Nx.UI.Tests/`
> - `tests/wasm/Nx.Web.Tests/`
> - `.agents/skills/identity-and-privacy/SKILL.md`
> - `docs/execution/560-temporary-password-must-change.md`

## Findings (master 9dffd7c5)

1. The server enforces nothing. `OrganizationScopeMiddleware.InvokeAsync` (`OrganizationScopeMiddleware.cs:38-108`) never looks at the flag, `AuthenticatedPrincipal` (`AuthenticatedPrincipal.cs:11-19`) does not hold it, and the sign-in reply only reports it (`IdentityHandlers.cs:159`). Prompt 53 planned the gate and its coordinator amendment deferred it until the app had a screen. Both ship here.
2. Resume loses the flag. `AuthenticateSessionReply` (`AuthenticateSessionReply.cs:22-36`) and `AuthenticateSessionOutcome` have no such field, although `SessionResumeFlow.Succeeded` (`SessionResumeFlow.cs:190-212`) has the member record that holds it. `SocketSessionTransport.AuthenticateAsync` passes a literal `false` (`SocketSessionTransport.cs:96`).
3. The chat app ignores it. `ServerConnectionGateway.cs:238` puts it on `PasswordSignInOutcome` and no view model reads it (`ChooseServerViewModel.cs:256-260`). `SessionLifecycle.SignInAsync` stores the token without it (`SessionLifecycle.cs:171-197`), so a restart opens the workspace. `SocketWorkspaceSession` sends requests as it is built: member names (`SocketWorkspaceSession.cs:96`) and push registration (`:134-145`).
4. The temporary password can be "changed" to itself, which clears the flag: `MemberAccountService.cs:204-212` verifies the current password and never compares the new one.
5. A member whose only roles are custom ones can lack `profile.password.change_own` (`MemberAccountHandlers.cs:93`, `MemberAccountService.cs:185`). Under a gate that member could do nothing at all.
6. Gating requests is not enough. A bound connection joins the realtime and room groups (`IdentityHandlers.cs:367-400`). `ConnectionRegistry.FindConnectionsByMember` feeds member pushes, the online-agent test used for assignment (`ConnectionRegistryAgentPresence.cs:29`) and also the disconnect of a disabled member (`SessionRealtimeControl.cs:56`).
7. The portal already shows `ChangePasswordForm` before the privacy notice (`AdminSession.cs:515-521`). But `MainLayout.razor:159-163` calls `ChannelAccountsScreen.SyncAsync` in every state, which lists channel accounts as soon as there is a client and does not list again for the same client (`ChannelAccountsScreen.cs:197-237`). Under a gate the channels screen would stay refused after the change. The portal ends its own session with `RevokeDeviceSession`, not `SignOutSession`.
8. `PrivacyNoticeWebSocketIntegrationTests.cs:215-227` asserts that a flagged member reads the notice status.

## Tasks

1. **Resume carries the flag.** Add `MustChangePassword` to `AuthenticateSessionOutcome` and to `AuthenticateSessionReply` (serialize order 4; update line `0x1005` of `wire-manifest.v1.txt`), and pass it through `SessionAuthOutcome` and `SocketSessionTransport`.
2. **Gate.** The principal holds the flag after sign-in and after resume. While it is set, `OrganizationScopeMiddleware` lets through, beside what it already passes without a principal, only `ChangeOwnPassword`, `SignOutSession`, and `RevokeDeviceSession` aimed at the caller's own current device session. Every other application packet, the privacy notice ones included, gets the refusal a missing permission gets today, with the same log line. A flagged member can change the password whatever their roles grant, in the middleware and in the service.
3. **Nothing is pushed.** A flagged connection joins no realtime or room group (also not when the member is added to a room while connected, `ConnectionGroupMembership`), receives no member-targeted push and does not count as an online agent. Revoking its session, or disabling or resetting the member, still notifies and disconnects it.
4. **The change.** While the flag is set, a new password equal to the current one is refused with `OpStatus.Invalid` and length 0. After a successful change, and before the reply is sent, every connection of that member on the node loses the flag and gets the groups and rooms a normal sign-in gives, with no reconnect.
5. **Chat app state.** The session exposes whether the change is required, and an event when that ends (`IAccountWorkspaceSession`, no default interface members). `SessionVaultEntry` stores the flag: written at sign-in, updated by every resume reply, cleared after a successful change. An offline start therefore still knows it, and a resume reply without it releases the screen.
6. **Chat app screen.** A full-window screen holds such an account before the privacy gate and before the workspace is attached, after a sign-in and after every restore, including prompt 555's restore by organization (a local privacy acknowledgement does not skip it; a waiting push target of 555 keeps waiting). While held, the app sends only the sign-in or resume, the change and the sign-out, on the first connection and on reconnects. After the change, member names and push registration start, then the privacy gate runs, then the workspace opens. Reuse `PasswordChangeViewModel`; say in words when the new password equals the temporary one. The screen offers sign-out, which releases the session once, as the privacy gate does. It has no close action and Escape does nothing. All text is in `vi-VN` and `en-US`.
7. **Portal.** In `AdminState.MustChangePassword` it sends only the change and the sign-out; the channel account list loads after the change. `ChangePasswordScreen` refuses a new password equal to the current one with its own text in both resx files.
8. Add the rule to the `identity-and-privacy` skill: what a flagged session may send, and that a new sender of member or group pushes must leave flagged connections out.

## Definition of done

- [ ] Host WebSocket tests with a flagged member: after sign-in, and again after `AuthenticateSession` (whose reply carries the flag), a chat read, the privacy notice status, a push registration and `RevokeDeviceSession` of another of the member's sessions are refused; sign-out and revoking the own session work.
- [ ] A host test changes the password and then, on the same connection, makes a request that was refused and receives a push. A second case does so for a member who holds only a custom role without `profile.password.change_own`.
- [ ] A host test shows a flagged connection gets no permission or room push, is not an online agent, and is still disconnected when the member is disabled.
- [ ] A test shows the temporary password is refused as the new one and the flag stays.
- [ ] `GetStatus_MemberWithMustChangePassword_StillReturnsOk` is replaced by the opposite assertion, and the PR says why.
- [ ] `Nx.Socket.Sessions.Tests` show the flag is stored at sign-in, follows the resume reply in both directions and is cleared by a change.
- [ ] `Nx.UI.Tests` show: after sign-in and after an offline restore the screen is up, no rooms are loaded and no member or push request is sent; after the change the privacy gate, then the workspace, follow and push registration starts; sign-out disposes the session once; Escape does not close the screen; the equal password is named.
- [ ] `Nx.Web.Tests` show no channel account request in `MustChangePassword`, the list after the change, and the equal-password text.
- [ ] Each new test fails when its change is reverted.
- [ ] The PR lists what was not checked: Android (back button, keyboard) and iOS, a real desktop window, macOS, and the portal smoke test if it could not run.

## Constraints

- D1 and D5: no new opcode; `WireProtocol.Version` stays 1; no compatibility path for stored entries or clients without the field. D10: the server is the authority, the client screen is not the protection. D11: strings in both resx files. D12: the portal stores no password, and no token before the change. D17: no password, e-mail or name in logs.
- No migration, permission node, audit action or log event id.
- The gate is a list of what is allowed, never a list of what is blocked.
- Do not hide flagged connections from every `FindConnectionsByMember` caller: the disconnect of a disabled member uses it.
- In the app, do not solve restart by not storing the token.

## Verification

`Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Socket.Sessions.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says. The portal changes, so also run `node wasm/Nx.Web/e2e/smoke.mjs` as the `admin-portal` skill says; its temporary-password check must still reach the change form.

## Out of scope

- A portal resume of a flagged session: the portal stores a token only after the change, and a password reset ends every session, so there is none to resume. The same reason means no screen for an account already in the workspace.
- Password expiry, whether other sessions are revoked on a change (each client keeps what it does today), and adding baseline permissions to custom roles.
- The notification tap (555): an account held by this screen has no workspace to open a room in.
