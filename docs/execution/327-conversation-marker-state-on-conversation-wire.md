# 327 — Carry conversation marker state (pin, mute, manual-unread) on `ConversationWire` and the inbox queries

> **Type:** feat
> **Scope:** `contracts/omnichannel` (three fields on one wire DTO), `server/omnichannel` (domain summary, two SQL select lists, reader, wire mapper), `client/Nx.Socket` (snapshot DTO copy only), tests
> **Depends on:** 322 (merged, owns `omni_conversation_marker`) and **323 merged** (323 owns `wire-dto-manifest.v1.txt` and `ContractUsageStructureTests.cs` until it merges). Must merge **before 325** (the Avalonia client prompt maps these fields). No migration (the table and its RLS exist since `0027`), no new packet, no new opcode, `WireProtocol.Version` stays 1.
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/Inbox/ConversationWire.cs`
> - `server/Nx.Domain/Omnichannel/ConversationSummary.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
> - `client/Nx.Socket/Omnichannel/ConversationSnapshot.cs`
> - `client/Nx.Socket/Session/SocketSession.Omnichannel.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/contracts/Nx.Contracts.Tests/ConversationMarkerContractTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ContractUsageStructureTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/ConversationMarkerReadStructureTests.cs` (new)
> - `tests/server/Nx.Application.Tests/ConversationMarkerInboxReadIntegrationTests.cs` (new, CI-only)
> - `tests/server/Nx.Host.Tests/OmnichannelGroupWireMapperTests.cs`
> - `tests/client/Nx.Socket.Tests/SocketSessionConversationSnapshotTests.cs` (new)

> **Coordinator constraints (binding):** dev phase, golden manifests are updated in the same PR; never edit an applied migration; never write "Org" for Organization; no `Nx`-prefixed type; no new line-count or file-count pin; the executor has no Docker (integration tests run only in CI, never skip or weaken them); `WorkspaceViewModel`/`SocketWorkspaceSession` are not touched.

## Context

Prompt 322 records the shared pin / mute / manual-unread state of a Zalo conversation in `omni_conversation_marker` and pushes it only through `ConversationMarkerChangedEvent` when someone changes it. A client that starts (or reconnects) therefore cannot know today's state: a pin set yesterday would vanish after a restart, which the owner treats as a bug. This prompt puts the same three values on `ConversationWire`, read in the same statements that already build the inbox rows, so `SyncConversations` and the conversation push carry them. State is shared per conversation, not per member, so it is the same for every caller who can see the conversation.

## Findings

- Verified (what exists): `omni_conversation_marker (organization_id, conversation_id, pinned, muted_until, manual_unread, updated_at)`, PK `(organization_id, conversation_id)`, forced RLS policy `nx_omni_conversation_marker_organization_isolation`, `GRANT ... TO nx_app` — `server/Nx.Infrastructure/Migrations/Scripts/0027_conversation_markers.sql:6-16,45-52`. A conversation with no marker row has no state. The effective-value type already exists: `ConversationMarkerState` (`Pinned`, `MutedUntil`, `ManualUnread`, `MutedUntilUnixMs` = `0` not muted / `-1` forever / the time) — `server/Nx.Domain/Omnichannel/ConversationMarkerState.cs:8-24`; the event uses the same projection (`OmnichannelRealtimeNotifier.cs:~108-114`).
- Verified (two select lists build every `ConversationSummary`, both must change): `InboxQuerySql.RowSelect` (`InboxQuerySql.cs:14-47`, used by `GetRows` for event rows) and `OmnichannelSql.SummarySelect` (`OmnichannelSql.cs:770-800`, used by `ListConversationsForMember` = `SyncConversations`, and `GetConversationSummary`). Both end `... c.kind, c.group_member_count` (ordinals 23, 24) and are read by the single `OmnichannelDataReaderMapper.ReadSummaryAsync` (`OmnichannelDataReaderMapper.cs:67-84`, kind at 23, group member count at 24). Both already `LEFT JOIN omni_conversation_read` and join `omni_contact` on `organization_id`, the pattern to copy; `SqlTenantIsolationGuardTests` requires every statement to be organization-scoped.
- Verified (wire): `ConversationWire` has orders 0-15 (last `GroupMemberCount = 15`) — `contracts/Nx.Contracts.Omnichannel/Inbox/ConversationWire.cs`; its golden line is `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt:26` (format `n:Name:Type`, bool is `Boolean`, `Int64` for long, e.g. line 4). `OmnichannelWireMapper.ToWire(ConversationSummary)` builds it (`OmnichannelWireMapper.cs:95-131`) and `ToGroupEventWire` (`:171-177`) reuses it, so the organization-wide `ConversationChangedEvent` carries the markers too (correct: the state is not per member). Sync returns `ConversationWire[]` via `ToWire(rows)` (`:133-141`).
- Verified (client): the snapshot is `ConversationSnapshot` (`client/Nx.Socket/Omnichannel/ConversationSnapshot.cs`, trailing defaulted members `Kind`, `GroupMemberCount`) copied by `CopyConversation(ConversationWire)` (`SocketSession.Omnichannel.cs:207-223`). `ContractUsageStructureTests.EveryServerToClientField_IsReadByClientProduction` fails a server-to-client field never read by `client/ui/app/wasm` code and fails an allow-list entry that has become live (`ContractUsageStructureTests.cs:134-156`, `IsRead` matches `.<Property>` by property name only). So the client copy must read `w.Pinned`, `w.MutedUntilUnixMs`, `w.ManualUnread` here, and reading `.ManualUnread` also makes the 322 exemption `s_unreadByClient["ConversationMarkerChangedEvent.ManualUnread"]` (line 45) stale: this prompt removes that one entry. The two `s_noClientSide` entries for `SetConversationMarker` / `ConversationMarkerChangedEvent` (lines 31-32) stay until prompt 325 names the packets.
- Verified (statement-count precedent, chat only): `tests/server/Nx.Application.Tests/ChatSendPathStatementCountIntegrationTests.cs` counts statements through `pg_stat_statements` with `SendPathHarness`; there is no omnichannel equivalent. The no-N+1 requirement is therefore enforced structurally (Task 6) plus an integration check that one `ListConversationsForMember` call returns markers for many conversations.
- Verified (no schema change needed): the join uses the primary key `(organization_id, conversation_id)`; no index is added.
- Suspected: the in-memory test store (`tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs:1171` `Summarize`) builds summaries without markers; that is fine (default state) and is not changed here. Confirm no test compares a summary to a wire with marker defaults wrongly (`grep -rn "new ConversationSummary" tests`).

## Tasks

1. **Contract** (`ConversationWire.cs`): append `[SerializeOrder(16)] public bool Pinned { get; set; }` ("Whether the conversation is pinned (shared by every member of the channel account)."), `[SerializeOrder(17)] public long MutedUntilUnixMs { get; set; }` ("End of the mute as Unix milliseconds, `0` when never muted, `-1` when muted forever; a past value means the mute expired."), `[SerializeOrder(18)] public bool ManualUnread { get; set; }`. Defaults mean "no marker".
2. **Golden** (`wire-dto-manifest.v1.txt:26`): append ` | 16:Pinned:Boolean | 17:MutedUntilUnixMs:Int64 | 18:ManualUnread:Boolean` to the `ConversationWire` line, nothing else. `wire-manifest.v1.txt` and `c2s-bounds.v1.txt` are unchanged (no packet, no array). `ConversationMarkerContractTests.cs`: add `ConversationWire_Markers_RoundTripAndDefaultToNone` (serialize a wire with `Pinned = true`, `MutedUntilUnixMs = -1`, `ManualUnread = true` and read it back; a default `ConversationWire` has `false`/`0`/`false`).
3. **Domain** (`ConversationSummary.cs`): add `public ConversationMarkerState Marker { get; init; } = new();` with doc "Gets the shared pin, mute and manual-unread state; the default means no marker row."
4. **SQL** (organization-scoped `LEFT JOIN`, no subquery): in both `InboxQuerySql.RowSelect` and `OmnichannelSql.SummarySelect` append after `c.group_member_count` the three columns `COALESCE(mk.pinned, false), mk.muted_until, COALESCE(mk.manual_unread, false)` (ordinals 25, 26, 27) and add, next to the `omni_conversation_read` join,
   `LEFT JOIN omni_conversation_marker AS mk ON mk.organization_id = c.organization_id AND mk.conversation_id = c.id`. Update the column-order comment (`InboxQuerySql.cs:15`, and add the same note on `SummarySelect`). Do not touch `WHERE`, `ORDER BY` or parameter numbers; `ListConversationsForMember`, `GetConversationSummary` and `GetRows` need no other edit. `OmnichannelDataReaderMapper.ReadSummaryAsync` sets `Marker = new ConversationMarkerState { Pinned = reader.GetBoolean(25), MutedUntil = <nullable DateTimeOffset at 26 via ReadNullableDateTimeOffsetAsync>, ManualUnread = reader.GetBoolean(27) }`.
5. **Wire mapper** (`OmnichannelWireMapper.ToWire(ConversationSummary)`): set `Pinned = summary.Marker.Pinned`, `MutedUntilUnixMs = summary.Marker.MutedUntilUnixMs`, `ManualUnread = summary.Marker.ManualUnread`. `ToGroupEventWire` keeps them (only read fields are zeroed). Add to `OmnichannelGroupWireMapperTests.cs`: `ToWire_Conversation_CarriesMarkers` (Pinned, a timed mute, forever mute = `-1`, never muted = `0`, manual unread) and `ToGroupEventWire_KeepsMarkers_AndStillZeroesReadFields`.
6. **Client snapshot** (`ConversationSnapshot.cs`): append defaulted members `bool Pinned = false, long MutedUntilUnixMs = 0, bool ManualUnread = false` after `GroupMemberCount`; `CopyConversation` passes `w.Pinned, w.MutedUntilUnixMs, w.ManualUnread` (make `CopyConversation` `internal static` if the new test needs it, like the existing `CopyChannelAccount`). `tests/client/Nx.Socket.Tests/SocketSessionConversationSnapshotTests.cs`: `CopyConversation_CarriesMarkers` and `CopyConversation_DefaultWire_HasNoMarkers`. The UI mapping is prompt 325, not here.
7. **Usage guard** (`ContractUsageStructureTests.cs`): delete only `s_unreadByClient["ConversationMarkerChangedEvent.ManualUnread"]`. If 323 has not merged, stop and file a `blocked` issue.
8. **Structure test** (`ConversationMarkerReadStructureTests.cs`, new; source-text assertions like `ConversationMarkerStructureTests`; no line counts; each detector with a known-bad self-test): (a) both `InboxQuerySql.cs` and `OmnichannelSql.cs` contain exactly one `LEFT JOIN omni_conversation_marker AS mk` whose `ON` clause contains `mk.organization_id = c.organization_id AND mk.conversation_id = c.id`; (b) no `(SELECT` subquery references `omni_conversation_marker` in either file (a correlated subquery per row would be the N+1); (c) the reader maps ordinals 25-27 and the select lists end with the three columns in that order (`COALESCE(mk.pinned, false), mk.muted_until, COALESCE(mk.manual_unread, false)`); (d) `ConversationWire` marker properties have no `Phone`, `Uid`, provider id or name members (privacy: only the three values travel).
9. **Integration test** (`tests/server/Nx.Application.Tests/ConversationMarkerInboxReadIntegrationTests.cs`, `[Trait("Category", "Integration")]`, same fixture shape as `ConversationMarkerStoreIntegrationTests.cs`: `PostgresTestDatabase`, migrate, `nx_runtime` data source; seed conversations through the same helpers that test uses): `ListConversationsForMember_ReturnsMarkerStateForManyConversations_InOneCall` (50 conversations, every third pinned, one forever-muted, one timed-muted, one manual-unread, one with no marker row = defaults; asserts per-conversation values from a single `ListConversationsForMemberAsync` call); `GetConversationSummary_ReturnsMarkers`; `GetRows_ReturnsMarkers_ForTheEventPath`; `MarkerState_IsNotVisibleAcrossOrganizations` (a marker recorded in organization A is absent from organization B's list and `GetConversationSummary`, with RLS active under `nx_runtime`); `ExpiredMute_IsReturnedAsAPastTime_NotZero` (the server returns the stored end; the client decides expiry). If `SendPathHarness`-style `pg_stat_statements` counting can seed omnichannel rows cheaply, additionally assert the statement count of one list call is equal for 3 and for 50 conversations; otherwise the structural test (Task 8b) is the guard and the PR says so.

## Constraints

- Skills: `omnichannel`, `identity-and-deployment`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`. Every statement keeps `organization_id` scoping in the join `ON` and the existing `WHERE c.organization_id = $1` (`do-not-do`, `SqlTenantIsolationGuardTests`); hand-written SQL and a hand-written reader, no ORM.
- The plausible wrong fixes: a second query per conversation or a correlated subquery (N+1; Task 8b fails it); a separate `GetMarkers` packet (a new packet is out of scope and splits state from the row it belongs to); joining on `conversation_id` alone (cross-organization leak); sending the provider uid, owner uid or push-intent rows (`omni_conversation_marker_push` is connector-internal and must never be read here); computing "muted now" on the server (the wire carries the stored end, expiry is the client's clock, same as the event); editing `0027` or adding a migration.
- Not in this prompt: any `ui/`, `app/`, `wasm/` change, the Avalonia mapping and UI (325), emitting a conversation event on marker change (322 emits the marker event only).
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `ConversationWire` has `Pinned` (16), `MutedUntilUnixMs` (17), `ManualUnread` (18) and `wire-dto-manifest.v1.txt` line 26 ends with exactly those three entries; `WireDtoManifestGoldenTests` and `ConversationMarkerContractTests.ConversationWire_Markers_RoundTripAndDefaultToNone` pass.
- [ ] `OmnichannelGroupWireMapperTests.ToWire_Conversation_CarriesMarkers` and `ToGroupEventWire_KeepsMarkers_AndStillZeroesReadFields` pass (forever = `-1`, never = `0`, group events keep markers, `LastReadSeq`/`UnreadCount` still `0`).
- [ ] `ConversationMarkerReadStructureTests` pass (one `LEFT JOIN omni_conversation_marker AS mk` per select list, organization-scoped `ON`, no subquery, ordinals 25-27) and fail on their known-bad inputs.
- [ ] CI integration `ConversationMarkerInboxReadIntegrationTests` pass: markers returned for 50 conversations from one list call, defaults for a conversation without a marker row, nothing visible across organizations.
- [ ] `SocketSessionConversationSnapshotTests.CopyConversation_CarriesMarkers` passes; `ContractUsageStructureTests` passes with `ConversationMarkerChangedEvent.ManualUnread` removed from `s_unreadByClient` and the other entries intact.
- [ ] `git diff --stat` touches no path outside `Declared paths`; no migration; `wire-manifest.v1.txt` and `c2s-bounds.v1.txt` unchanged.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, never against Nx.sln:
dotnet build contracts/Nx.Contracts.Omnichannel/Nx.Contracts.Omnichannel.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Avalonia mapping, list UI and actions (prompt 325); a read-side change for internal chat; per-member markers; any connector change; emitting `ConversationChangedEvent` when a marker changes; exposing markers through a new packet or list query; changing `omni_conversation_marker_push`.
