# 568 — An administrator sees that a customer channel is down, and since when

> **Type:** feat (omnichannel)
> **Scope:** two facts on a channel account (down since, served by a connector), the portal's channel screens, the manager banner of the app
> **Depends on:** nothing open. Prompt 566 (polls, migration 0049) runs at the same time and touches the resx files of `ui/`, `socket/Nx.Socket/`, `app/Nx.Shell/Services/`, the wire golden files and the schema pins; prompts 569 and 570 run at the same time too. Keep edits in shared files additive.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/Accounts/`
> - `server/Nx.Domain/Omnichannel/`
> - `server/Nx.Abstractions/Persistence/Omnichannel/`
> - `server/Nx.Application/Omnichannel/Accounts/`
> - `server/Nx.Infrastructure/Migrations/Scripts/0050_channel_account_health.sql`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `server/Nx.Handlers/Realtime/ChannelAccountRealtimeNotifier.cs`
> - `satellites/Nx.Connector.Zalo/Runtime/`
> - `satellites/Nx.Connector.Messenger/Runtime/`
> - `satellites/Nx.Satellites.Runtime/`
> - `socket/Nx.Socket/Omnichannel/`
> - `app/Nx.Shell/Services/Omnichannel/ChannelAccountRegistry.cs`
> - `ui/Nx.UI.Core/Models/ChannelAccountNoticeItem.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`
> - `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/CustomerInfoViewModel.cs`
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml` (the comment above the banner only)
> - `ui/Nx.UI.Showcase/`
> - `wasm/Nx.Web.ViewModels/Screens/`
> - `wasm/Nx.Web/Pages/`
> - `wasm/Nx.Web/Layout/MainLayout.razor`
> - `wasm/Nx.Web/Resources/`
> - `tests/`
> - `.agents/skills/omnichannel/SKILL.md`
> - `docs/execution/568-channel-account-health.md`

## Findings (origin/master 9579ac7a)

1. `omni_channel_account` holds `state`, `state_reason`, `updated_at` and `last_connected_at`. `SetChannelAccountState` (`ChannelAccountSql.cs:46-53`) rewrites `updated_at` on every write and `last_connected_at` whenever Active is written, so nothing says when the trouble began. Two more statements write the state: the upsert and the disconnect in `AccessTokenAccountSql.cs:22-46`.
2. A connector that is stopped or killed writes nothing, so its accounts stay Active and green (`ZaloAccountRuntime.cs:374-388`). The same holds for an account beyond the account limit and one whose lease another process holds (`ZaloRuntimeRegistry.cs:202-205, 229-233`). Nothing tells such an account from a quiet healthy one.
3. The portal's badge and banner count only NeedsRelogin (`MainLayout.razor:75-77, 115-118`, `ChannelAccountsScreen.SetRows`). An account that has been Degraded for a day shows in neither.
4. The app's manager banner is shown only for accounts linked with a QR code (`ChannelAccountRegistry.BuildNotices`), so a Page whose token was refused is announced to nobody in the app.
5. Reason, last connection and proxy are redacted for callers who may not manage accounts, in two places: `ChannelAccountService` and `ChannelAccountRealtimeNotifier`. Prompt 32 decided that agents learn only that sending is not possible. This prompt keeps that.

## Tasks

1. **Migration 0050**: two nullable `timestamptz` columns on `omni_channel_account`, `down_since` and `served_at`, with a comment each. No index. The account NOTIFY trigger stays as it is: `served_at` must never fire it. Nothing is backfilled (the table has forced row security).
2. **`down_since`** is kept by the statements that write the state, with one shared SQL fragment: Active and Disabled clear it; Degraded and NeedsRelogin set it when it is null and keep it otherwise; Connecting leaves it. A move from Degraded to NeedsRelogin therefore keeps the first moment.
3. **`served_at`**: each connector stamps the accounts it really serves, at the start of its sweep, with one statement per organization over an array of ids. Zalo: the accounts whose runtime this process owns. Messenger: the accounts it handles in the sweep. A failed stamp is logged like any failed sweep item and never stops the sweep. Say in the PR how long one sweep can block at most, and choose the threshold of task 4 above it.
4. **Not served**: an Active account whose `coalesce(served_at, updated_at)` is older than 5 minutes (raise it if task 3 requires it). Compute it in the SELECT with the database's clock; one named constant. It is a read-time fact: the connector owns the state and nobody rewrites it. Its moment is that `coalesce` value.
5. **Wire**: `ChannelAccountWire` gets `DownSinceUnixMs` (0 when not down; for an account that is not served, the moment of task 4) and `IsUnserved`. Both are for managers only: clear them in both redaction places. Follow the wire skill for the golden files. `WireProtocol.Version` stays.
6. **Portal**, channel screen: under the state, "Mất kết nối từ {time}" while down, in place of "Kết nối gần nhất"; an account that is not served has its own badge text "Không có dịch vụ kết nối" and one line of help: the connection service of this channel is not running on the server. An account needs attention when it is NeedsRelogin, not served, or Degraded for at least 10 minutes. The navigation badge, the shell banner, the sort order and the overview use that one rule, written once. The banner text must no longer speak of signing in only. The 60 s poll already brings the read-time fact; a Degraded row must also pass the 10 minutes without a new event.
7. **App**: the managers' banner covers every NeedsRelogin account, whatever its linking, with a wording that fits both a QR code and a token and names no platform (D15). No banner, time or reason for anyone else.
8. **Skill**: one or two lines in the omnichannel skill: who writes `down_since` and `served_at`, and that a new connector must stamp the accounts it serves.

## Definition of done

- Integration tests on PostgreSQL: each transition of task 2, including Degraded to NeedsRelogin to Active and the token upsert and disconnect; stamping changes only the given organization's rows and sends no `nx_omni_account` notification; not served for a null stamp with an old `updated_at`, for an old stamp, and not for a fresh one or a non-Active account.
- Each connector has a test that a sweep stamps the served accounts and not the others (Zalo: over the limit, lease held elsewhere), and that a failing stamp does not stop the sweep.
- Tests that a caller without the manage permission gets neither field, for the list and for the event.
- Portal tests for the attention rule at its limits (9 and 10 minutes, passing with time only), for the badge and banner count and for the overview.
- App tests: a token-linked account in NeedsRelogin shows the banner to a manager and to nobody else.
- The migration-pinned tests and the schema snapshot are updated as the skill `postgres-and-tenancy` lists them.

## Constraints

- No branch on the platform (D15). No new call to a provider. No push and no log with a display name (D17).
- The state machine of the connectors does not change, and sending is refused exactly when it is today.

## Verification

Build and test every touched project one at a time, then `tests/architecture/Nx.Architecture.Tests` and `tests/contracts/Nx.Contracts.Tests`. Say what needed Docker and did not run.

## Out of scope

A push or desktop notification about a channel, a periodic check of a Page token, anything shown to agents, expiry of queued replies.
