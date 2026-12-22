# 362 — Access-token linking is one generic flow, not a Facebook service

> **Type:** refactor
> **Scope:** `shared: omnichannel wire contract` (contracts, server, socket client, admin portal)
> **Depends on:** 360 and 361 (both merged); runs in parallel with 370 and 371
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `server/Nx.Abstractions/Omnichannel/*`
> - `server/Nx.Abstractions/Persistence/Omnichannel/*`
> - `server/Nx.Domain/Omnichannel/*`
> - `server/Nx.Application/Omnichannel/*`
> - `server/Nx.Application/Omnichannel/Accounts/*`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/*`
> - `server/Nx.Handlers/Omnichannel/OmnichannelHandlers.cs`
> - `server/Nx.Host/Composition/*`
> - `satellites/Nx.Connector.Messenger/Outbound/MessengerMessageSender.cs`
> - `client/Nx.Socket/**`
> - `ui/Nx.UI.Showcase/**`
> - `wasm/Nx.Web/**`
> - `wasm/Nx.Web.ViewModels/**`
> - `tests/**`
> - `.agents/skills/omnichannel/**`
> - `.agents/skills/admin-portal/SKILL.md`
> - `docs/deploy/messenger-webhook.md` (only the renamed names)

## Context

Connecting a Facebook Page is really "link an account with an access token", which `AccountLinking.AccessToken` already describes. The packet, service, store, SQL and portal dialog are all named after Facebook, so the next token-linked platform would copy the whole column. This prompt makes the flow generic, as 361 did for QR login.

Owner decision (2026-12-22): **no backward compatibility**; delete the old names and shapes.

## Findings

- Verified: packet `ConnectFacebookPage` `0x400C` with `ChannelAccountId`, `PageId`, `DisplayName`, `PageAccessToken`; bounds 32, 100 plus slack, 512.
- Verified: `FacebookPageAccountService` hard-codes `ChannelKind.FacebookPage`; `FacebookPageCredentials` requires digits for the Page id; `FacebookPageAccountSql` hard-codes `channel_kind = 2`; `PostgresFacebookPageAccountStore` sits in `PostgresChannelAccountStore.cs`.
- Verified: `ChannelAccountService.ChangeAccountAsync` already picks the direct disconnect by `AccountLinking.AccessToken`, but calls a Facebook-named store.
- Verified: `ChannelKindProductionGuardTests.s_literalAllowList` exempts exactly these two server files.
- Verified: `ChannelAttachmentCapabilities` holds `ZaloMaxBytes`, `MessengerMaxBytes` and `MessengerMaxTextChars` beside a pass-through `Find`.
- Verified: `LocalizationParityTests.Razor_LocalizerKeys_ExistInBothResx` scans only `.razor` literals. Keys read through `ChannelPresentationTable` (`KindLabelKey`, `AddLabelKey`, `QrLoginTextKeys`) are no longer checked by any test.
- Verified: `wasm/Nx.Web/e2e/smoke.mjs` already fails on `master`, at the choose-server step (waiting for `#login-server`) and later at a check that reads the old `nx.admin.session` storage key. CI does not run it.
- Suspected: `ChaChaPageTokenProtector` binds the organization and account id as associated data. Confirm that it does not depend on any name changed here.

## Tasks

1. Contracts:
   - Rename the packet to `ConnectAccessTokenAccount`: `ChannelAccountId`, `Kind`, `ExternalAccountId`, `DisplayName`, `AccessToken` in that order, same opcode and bounds.
   - Add `ExternalAccountIdFormat` (`Any = 0`, `Digits = 1`) and a column of that type to `ChannelCapabilities`; Facebook is `Digits`, others `Any`.
   - Split `ChannelCapabilitiesTable` into one internal static class per platform (`Capabilities/Platforms/ZaloPersonalCapabilities.cs`, `FacebookPageCapabilities.cs`), each owning its row and its limits. The table only lists them. Delete `ChannelAttachmentCapabilities` and point its callers at `ChannelCapabilitiesTable.For(kind)`.
   - Update manifests, bounds file and contract tests by hand.
2. Server: `IAccessTokenAccountService` / `AccessTokenAccountService`, `IAccessTokenAccountStore` / `PostgresAccessTokenAccountStore` (own file), `AccessTokenAccountSql`, `AccessTokenAccountChange`, `AccessTokenCredentials`. The kind is a parameter everywhere, and the three SQL statements filter by a bound `channel_kind`. Service rules:
   - `Kind` undefined or not linked by `AccessToken`: `OpStatus.Invalid`;
   - non-empty account id of another kind or organization: `OpStatus.NotFound`;
   - external id must match the platform's `ExternalAccountIdFormat`; token characters and lengths as today.
3. Socket client: `ConnectAccessTokenAccountAsync(ChannelKind kind, …)`.
4. Portal: `AccessTokenConnectFlow`, `AccessTokenDialog.razor`, neutral element ids, texts taken from the presentation row. Visible texts stay the same.
5. Empty the `s_literalAllowList` of `ChannelKindProductionGuardTests` and simplify the guard so that no server file outside `contracts/` may name a platform member.
6. Tests: rename and adapt; add `Connect_KindWithoutTokenLinking_ReturnsInvalid`, `Connect_AccountOfAnotherOrganization_ReturnsNotFound` and an integration test that a connect for one kind never overwrites an account of another kind. Delete tests that only pinned removed names or source text.
7. Add `ChannelPresentationTable_EveryTextKey_ExistsInBothResx`, covering every text key of every row, including the new access-token texts.
8. Repair `smoke.mjs`: the choose-server step and the storage key check, plus the ids renamed by this prompt. Run it if PostgreSQL and a browser are available; otherwise say in the PR which steps were not run.
9. Update the skill files and the deployment document that name the old types.

## Constraints

- `omnichannel`, `identity-and-deployment`, `csharp-aot`, `testing`, `do-not-do`: the token stays write-only: encrypted before the store, never in a reply, event, log, audit row or browser storage. `organization_id` stays in every statement.
- Keep `IPageTokenProtector`, `NX_PAGE_TOKEN_KEY` and every deployment name: they belong to the deployment configuration and to the connector.
- Plausible wrong fixes: dropping the digits check because it is Facebook-specific; one service subclass per platform; keeping `ChannelAttachmentCapabilities` as a facade.
- Deleting a test needs a reason in the PR; permission, isolation, secrecy and wire coverage must not shrink.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "ConnectFacebookPage|FacebookPage(Account|Change|Credentials|Connect|Dialog|Phase|Field)|ChannelAttachmentCapabilities" -- contracts server satellites client ui wasm tests .agents` prints nothing.
- [ ] `git grep -nE "ChannelKind\.(ZaloPersonal|FacebookPage)" -- 'server/*.cs'` prints nothing.
- [ ] The manifest lists `ConnectAccessTokenAccount` at `0x400C` with the five fields of task 1.
- [ ] A Page id with a letter is still refused with `OpStatus.Invalid`.
- [ ] The tests named in task 6 pass.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Sidecar webhook, the encryption key and its format, any migration, and new platforms.
