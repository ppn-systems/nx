# 803 — Files of customer conversations can be deleted, and the library filters by conversation and contact

**Skills:** `omnichannel`, `postgres-and-tenancy`, `wire-and-handlers`, `identity-and-privacy`, `avalonia-client`, `testing`.
**Depends on:** 824 merged (names in the client). 825 (Modal to Dialog in the views) may run at the same time. 827 (portal) waits for this one. Migration number: **0071**.

## Why

The owner decided on 2026-12-31 that an administrator can delete any file the library lists, to free storage. Since 798 that works for files of chat rooms. A file of a customer conversation (Zalo, Messenger), sent by an agent or received from the customer, is still refused. The library also cannot list the files of one customer conversation or one contact (issue 1078).

## Findings (at `d19ce4bc`; read, not run)

Short paths: INF = `server/Nx.Infrastructure/Persistence`, APP = `server/Nx.Application`.

- The refusal is one condition, `PostgresFileDeletionStore.cs:62-67`: purpose is not `ChatAttachment`, or `room_id` is null, or an `omni_message` holds the object. `RetireObject` and the purge (`RetentionSql.cs:159-195`) also take only `ChatAttachment`.
- Customer files: purpose 4 (an agent's upload, `room_id` null) or 5 (`OmniMedia`). One object can be held by several `omni_message` rows, in several conversations. Nothing else shares its `object_key`, so `WithCopies` means nothing here.
- `omni_message` changes get their `mod_seq` from a deferred trigger at commit (script 0033). `trg_omni_message_delivery_notify` does not need to fire.
- A send locks its conversation, then the object `FOR SHARE` while committed (`StorageSql.cs:64-70`), then inserts. A message that quotes another needs `KEY SHARE` on that row. A connector needs the object to stay committed until it has sent it. Contact erasure locks messages, then the object (`PostgresDataSubjectErasureStore.cs:341-363`).
- A backfill cannot bring a file back: the insert does nothing on conflict.
- App: for customer rows `ModSeq` is 0 in `RoomTimelines.Put`, so an older push that arrives late brings the file back; and `RoomList` treats an unknown old row with a push as a new message and notifies.

## Decided

1. **Who may delete:** both library rights, as in 798. A file an agent sent follows the rank rule of 798. A file with no member as sender (customer, member of a customer group, sent from the phone) needs no rank.
2. **Refused:** a file a quick reply holds (`NotAllowed`); a file while one of its messages is still waiting to be sent (new `FileRemovalStatus.Pending`, answered `Unavailable`); a legal hold of the organization. An object held by both a room message and a customer message stays refused, and so does one that no visible message holds.
3. **Migration 0071** adds `attachment_removed_at timestamptz NULL` and `attachment_removed_by uuid NULL` to `omni_message`. No trigger. An index on (`organization_id`, `conversation_id`, `attachment_object_id`) only if a measured plan needs it; say what was measured.
4. **One transaction, in this order:**
   1. the organization's hold, `FOR SHARE` (as now);
   2. every message that holds the object and is not marked, recalled ones too, ordered by `conversation_id, seq`, `FOR NO KEY UPDATE`. Not `FOR UPDATE`: it can deadlock with a send that quotes the picture;
   3. refuse in this order: none visible, sender not allowed, hold, any message `Pending`;
   4. retire the object (purposes 4 and 5); no row means somebody was faster: `NotFound`, no audit row;
   5. look again whether a quick reply holds it, and roll back if so;
   6. mark the messages; if more rows come back than were locked in 2, roll back as `Pending`;
   7. one audit row per message (action 107, ids and size only, the conversation id under the existing key `roomId`), commit.
5. `attachment_object_id` stays on the message. The purge accepts a holder whose `attachment_removed_at` is set, and purpose 5.
6. **After the commit** read each message again and push it through `IConversationRealtimeNotifier.PublishChannelMessageAsync`, in a `try` of its own: a failure there is logged and the answer stays "deleted".
7. **Shown like in 796:** the text stays and the message says that an administrator removed its file. `ChannelMessageWire` gets one appended field (order 23) of the existing enum `RemovedFileKind`; `Nx.Contracts.Omnichannel` references `Nx.Contracts.Chat` for it. Name, type and size are not sent any more; the object id is, so that a device deletes its copy. Nothing for a recalled message.
8. **App:** a row with a removed file is never a new message (no alert, no unread), and a row with a lower change number never replaces a newer one. The comparison exists in `RoomLoad.IsNewer`.
9. **List filter:** `ListLibraryFiles` gets `ConversationId` (order 11) and `SenderContactId` (order 12), appended. Each excludes the other, `RoomId` and `SenderMemberId` (`Invalid`). `SenderContactId` means what the contact sent in direct conversations. Filter by the message the row shows, so that the list never names another place than the filter. A file whose message is marked is not listed and not counted.
10. Exports say `attachmentRemovedByAdministratorAt`, as the member's export does since 796. Erasing a contact clears both columns.
11. Known and accepted, to be named in the pull request: a file whose message is stored twice (own echo before the answer) has two objects, and deleting one leaves the other; the platform keeps its copy.

## Tasks

Migration and the files pinned to the migration set; deletion store, service and purge; list and figures; wire, mapper and goldens; socket fields; app display and the two rules of decided 8; exports and erasure; `docs/pdp-compliance.md` and the sentence of `identity-and-privacy`. Socket members only the portal will read go into `DeadMemberAllowList` with 827 as the reason. The portal's audit log needs the key `contactId` with its text in both languages, because the list's audit row writes it.

Tests that must exist (integration where they need PostgreSQL):
- two organizations; missing right; rank of an agent; a customer's file without rank;
- a send of the same object racing the deletion, and a send that quotes the picture;
- a waiting send refuses; a quick reply refuses, also when it is saved during the deletion;
- one object in two conversations; a recalled second holder, and then the purge takes the object;
- a repeated and a simultaneous request give one audit row; a failed read after the commit still answers "deleted";
- filters by conversation and by contact: paging without gap or repeat, nothing of another organization, combinations refused;
- app: text and sentence shown, the cached file gone, no alert for an old changed row, a late older push does not bring the file back.

## Declared paths

- `server/Nx.Infrastructure/Migrations/Scripts/0071_*.sql`, INF `Storage/**`, `Retention/**`, `Omnichannel/**`, `DataSubjects/**`
- `server/Nx.Abstractions/Storage/**`, `server/Nx.Abstractions/Persistence/DataSubjects/**`, APP `Storage/**`, `Identity/AuditDetail.cs`, `Identity/DataSubjects/**`
- `server/Nx.Domain/Omnichannel/Messaging/**`, `server/Nx.Handlers/Internal/**`, `server/Nx.Host/Startup.cs`, `server/Nx.Host/Composition/**`
- `contracts/Nx.Contracts.Omnichannel/**`, `contracts/Nx.Contracts.Storage/C2S/ListLibraryFiles.cs`
- `socket/Nx.Socket/Omnichannel/**`, `socket/Nx.Socket/Storage/**`, `app/Nx.Shell/Services/Omnichannel/**`, `ui/Nx.UI.ViewModels/Workspace/**`, and where the app shows a removed file
- `wasm/Nx.Web.ViewModels/Screens/AuditLog/**`, `wasm/Nx.Web/Resources/Strings*.resx` (the one audit text)
- `docs/pdp-compliance.md`, `.agents/skills/identity-and-privacy/SKILL.md`, and `tests/**` for these, golden files and `DeadMemberAllowList.cs` included

## Constraints

- No text, file name, customer name or phone number in logs, audit or push payloads to devices.
- `WireProtocol.Version` is not raised; fields are only appended.
- Files of private channels and 1-1 messages stay closed in the library. This prompt does not touch that rule, and no privacy notice text changes.
- Nothing is sent to Zalo or Facebook by a deletion.

## Definition of done

- [ ] All tests above exist, and each fails without its rule (say how you checked the two races)
- [ ] `EXPLAIN` of the new list statements on a large table is in the pull request, or the PR says that no PostgreSQL was available
- [ ] Migration snapshot, schema history, wire manifests and round trips are updated
- [ ] Server, contracts, socket, client (in parts), portal and architecture tests pass; `python3 .agents/check_instructions.py` reports 0 findings
