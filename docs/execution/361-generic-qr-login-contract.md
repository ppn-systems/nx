# 361 — QR login is one generic linking flow, not a Zalo packet

> **Type:** refactor
> **Scope:** `shared: omnichannel wire contract` (contracts, server, socket client, admin portal)
> **Depends on:** none (runs in parallel with 360, 363, 364 to 367)
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `server/Nx.Abstractions/Omnichannel/*`
> - `server/Nx.Domain/Omnichannel/ZaloQrLoginUpdate.cs`, `server/Nx.Domain/Omnichannel/QrLoginUpdate.cs`
> - `server/Nx.Application/Omnichannel/OmnichannelService.cs`, `server/Nx.Application/Omnichannel/OmnichannelLogging.cs`
> - `server/Nx.Application/Omnichannel/Accounts/ChannelAccountService.cs`
> - `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
> - `server/Nx.Handlers/Realtime/{OmnichannelRealtimeNotifier,RealtimeFailureLog,RealtimePublisher}.cs`
> - `server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs`
> - `client/Nx.Socket/**`
> - `wasm/Nx.Web/**`
> - `wasm/Nx.Web.ViewModels/Screens/*`, `wasm/Nx.Web.ViewModels/Channels/*`, and the portal file that holds `ChannelPresentationTable`
> - `tests/contracts/**`, `tests/client/Nx.Socket.Tests/**`, `tests/wasm/**`
> - `tests/server/Nx.Application.Tests/ChannelAccountServiceFacebookDisconnectTests.cs`, `tests/server/Nx.Application.Tests/OmnichannelServiceTests.cs`, `tests/server/Nx.Application.Tests/QrLogin*.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelEventRelay*.cs`, `tests/server/Nx.Host.Tests/Realtime/OmnichannelRealtimeNotifierTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelWebSocketIntegrationTests.cs` (only the lines that use the renamed members; 360 edits other lines of this file)
> - `tests/server/Nx.Server.TestDoubles/RecordingOmnichannelRealtimeNotifier.cs`
> - `.agents/skills/omnichannel/reference/{contract-names,zalo-personal}.md` (only the QR login lines)
> - `.agents/skills/admin-portal/SKILL.md`

## Context

`ChannelCapabilities.Linking` already says how a platform is linked (`QrLogin` or `AccessToken`), but the packets are named after Zalo. A second QR-linked platform would need four more packets and a second portal dialog. This prompt names the flow after the linking method and puts the platform in a field.

Owner decision (2026-12-22): **no backward compatibility**; old names and shapes are deleted, not kept as aliases.

## Findings

- Verified packets: `StartZaloQrLogin` `0x4000`, `StartZaloQrLoginReply` `0x4001`, `CancelZaloQrLogin` `0x4002`, `ZaloQrLoginUpdatedEvent` `0x4800`, enum `ZaloQrLoginStatus`.
- Verified: `StartZaloQrLogin` carries only `ChannelAccountId`. `ChannelAccountService.SelectQrLoginKind` therefore guesses the platform and fails closed when two platforms use QR login, so a second one could not be connected at all.
- Verified: `ConnectorCommandRecord.ChannelKind` already routes the command to the right connector (`ClaimConnectorCommands` filters by `channel_kind`). No connector change is needed.
- Verified: `nalix-core/reference/packets-and-opcodes.md` allows renaming and reshaping before the first public release in one PR with handlers, clients, tests, manifest and docs; `WireProtocol.Version` stays `1`.
- Verified: portal types `ZaloLoginFlow`, `ZaloLoginPhase`, `ZaloLoginDialog.razor`; `Channels.razor` has the fixed buttons `channels-add` and `channels-add-fb`; `wasm/Nx.Web/e2e/smoke.mjs` uses element ids.
- Verified: `ChannelClientCapabilities.ZaloRelogin` in `client/Nx.Socket/Omnichannel/ChannelAccounts.cs` always returns `true`, so `ChannelAccountsScreen.NeedsUnavailableRelogin` is always `false`. Both are dead.
- Suspected: none.

## Tasks

1. Rename the packets to `StartQrLogin`, `StartQrLoginReply`, `CancelQrLogin`, `QrLoginUpdatedEvent` and the enum to `QrLoginStatus`, including files and `OmnichannelOpCode` constants. Opcode numbers and enum values stay. `StartQrLogin` gains `ChannelKind Kind` at order 1. Follow how other C2S packets validate enum fields.
2. Update `wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt` and the contract tests by hand.
3. Server: rename `StartZaloQrLoginResult`, `ZaloQrLoginUpdate`, the service, notifier, relay, log and `RealtimeOperation` members to the `QrLogin` form; log event ids stay. Rename `ZaloTosWarningVersion` to `QrLoginWarningVersion`; the audit JSON key `tosWarningVersion` stays. Rules of `StartQrLoginAsync(context, kind, channelAccountId, ct)`:
   - empty account id: `Kind` must be defined and linked by `QrLogin`, else `OpStatus.Invalid`;
   - non-empty id: the account must exist in the caller's organization, have that `Kind` and be linked by `QrLogin`, else `OpStatus.NotFound`;
   - a refused request queues no command.
   Delete `SelectQrLoginKind`, `QrLoginKind` and their tests.
4. Socket client: `StartQrLoginAsync(ChannelKind kind, Guid channelAccountId, …)`, `CancelQrLoginAsync`, `SubscribeQrLoginUpdated`, `StartQrLoginOutcome`, `QrLoginSnapshot`. Delete `ZaloRelogin` and everything only it kept alive, with its resource strings.
5. Portal: `QrLoginFlow`, `QrLoginPhase`, `QrLoginDialog.razor`; `Open` takes the kind. Render the "add account" buttons from `ChannelPresentationTable.All`: add to its row the resource keys the page needs (`AddLabelKey`, and the keys of dialog texts that name a platform), and choose the dialog by `ChannelCapabilitiesTable.For(kind).Linking`. Button order and visible Vietnamese and English texts stay the same. Element ids become neutral; update `smoke.mjs`.
6. Tests: update the existing QR login tests to the new names. Add `StartQrLogin_KindWithoutQrLinking_ReturnsInvalid`, `StartQrLogin_AccountOfAnotherKind_ReturnsNotFound` and `StartQrLogin_AccountOfAnotherOrganization_ReturnsNotFound`, each asserting that no command was created. Delete tests that only pinned removed members or source text.
7. Update the skill files that name the old packets.

## Constraints

- `nalix-core`, `omnichannel`, `admin-portal`, `testing`, `do-not-do`: permission `omnichannel.channel_account.manage` is still checked in the handler and in the service; the QR image is never logged, stored or put in browser storage.
- Plausible wrong fixes: a new contracts project per platform; an interface or alias keeping the old names; a `switch` on `ChannelKind` in the portal.
- Other prompts edit neighbouring files at the same time. Do not reformat or reorder code you do not change. Before opening the PR, fetch `origin/master`; if it moved, merge it into the branch (no rebase) and run the verification again.
- Do not touch `ConnectFacebookPage`; prompt 362 owns it.
- Deleting a test needs a reason in the PR; permission, isolation and wire coverage must not shrink.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -niE "ZaloQrLogin|ZaloLogin(Flow|Phase|Dialog)|ZaloRelogin|SelectQrLoginKind" -- contracts server client ui wasm tests .agents` prints nothing.
- [ ] The manifest lists `StartQrLogin` at `0x4000` as `0:ChannelAccountId:Guid | 1:Kind:ChannelKind`, and `0x4001`, `0x4002`, `0x4800` under their new names.
- [ ] The three tests named in task 6 pass.
- [ ] The portal still shows one add button per platform, with unchanged texts.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Access-token linking (362), the connectors, new platforms, and new portal features.
