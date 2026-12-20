# 219 — Delete the last write-only server paths (push device last-success tracking, inbound event ReceivedAt) and store-interface methods nothing in production calls

> **Coordinator decisions (binding):**
> - Nx is in the dev phase: no wire contract changes (verified: none of the members below is on the wire), `WireProtocol.Version` stays 1, no golden manifest edit. One forward migration is added (`0020`); never edit an applied migration (`0001_baseline.sql` keeps its `last_success_at` column definition).
> - Branch name: `refactor/219-remove-last-write-only-server-paths`. Never rebase: merge `origin/master`.
> - The executor has no Docker: run only the `.csproj` commands below that need no Testcontainers. The Docker-backed tests edited here (`BaselineSchemaMigrationTests`, `SqlMigrationRunnerHistoryIntegrationTests`, `SchemaCatalogSnapshotTests` via its snapshot, `DeferredSessionAdoptionIntegrationTests`, `PostgresOmnichannelStoreIntegrationTests`) are CI-run: say so in the PR body.
> - Never skip or weaken a test. An assertion may be removed only where it asserts a member this prompt deletes, and the behaviour it protected must stay covered (see the tasks).
> - Never add a per-file line-count test (owner decision). Every deletion below is locked by a structural assertion in the new `StoreInterfaceCallerGuardTests.cs` (reflection or source scan), not by counts.
> - Never write the abbreviation "Org" (write "Organization"). No `Nx` prefix on new C# type names.

> **Type:** refactor
> **Scope:** `server/Nx.Domain`, `server/Nx.Abstractions`, `server/Nx.Infrastructure` (push, omnichannel, chat persistence + one migration), `satellites/Nx.FCM`, the in-memory test doubles, and the tests that read the deleted members
> **Depends on:** 218 (shares `InMemoryChatStore.Contacts.cs`; merge `origin/master` after 218 lands and keep its policy calls intact). Prompt 206 deliberately deferred these three items.
> **Declared paths:**
> - `server/Nx.Domain/Push/PushDeviceRecord.cs`
> - `server/Nx.Abstractions/Persistence/Push/IPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PostgresPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/Push/PushSql.cs`
> - `server/Nx.Infrastructure/Migrations/Scripts/0020_drop_push_device_last_success_at.sql` (new)
> - `satellites/Nx.FCM/Delivery/PushDispatcher.cs`
> - `server/Nx.Domain/Omnichannel/InboundEventRecord.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelDataReaderMapper.cs`
> - `server/Nx.Abstractions/Persistence/Chat/IDirectMessagePolicyStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/PostgresDirectMessagePolicyStore.cs`
> - `server/Nx.Infrastructure/Persistence/Chat/ChatSql.Contacts.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IConversationStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresConversationStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/OmnichannelSql.cs`
> - `tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs` (new)
> - `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlMigrationRunnerHistoryIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt`
> - `tests/server/Nx.Application.Tests/DeferredSessionAdoptionIntegrationTests.cs`
> - `tests/server/Nx.Application.Tests/SqlSmokeCatalog.cs`
> - `tests/server/Nx.Application.Tests/PostgresOmnichannelStoreIntegrationTests.cs`
> - `tests/satellites/Nx.FCM.Tests/TestSupport.cs`
> - `tests/satellites/Nx.FCM.Tests/DispatcherTests.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryOmnichannelStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemorySendPrecheckStore.cs`
> - `tests/server/Nx.Server.TestDoubles/InMemoryChatStore.Contacts.cs`
> - `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs`
> - `tests/server/Nx.Host.Tests/OmnichannelInboundWorkerIsolationTests.cs`

## Context

Prompt 206 (`docs/execution/206-remove-server-dead-record-fields.md`, "Suspected / deliberately deferred") left three items for a separate prompt: `PushDeviceRecord.LastSuccessAt` with `MarkDeviceSuccessAsync`, `InboundEventRecord.ReceivedAt`, and a sweep of store-interface methods that only tests call. All facts below were re-verified on master `a5d3bd77`.

## Findings

**1. `PushDeviceRecord.LastSuccessAt` / `IPushDeliveryStore.MarkDeviceSuccessAsync` — correction of the audit, then delete.**

- The audit said `MarkDeviceSuccessAsync` has no production caller. That is wrong: `satellites/Nx.FCM/Delivery/PushDispatcher.cs:87` calls `_store.MarkDeviceSuccessAsync(organization, targets[i].Id, ct)` for every `PushOutcome.Accepted` device. So the path is wired. It is still dead in value: it writes `push_device.last_success_at` (`PushSql.cs:97-101`) and nothing reads that column. Verified readers of the value: the mapper copies it into `PushDeviceRecord.LastSuccessAt` (`PostgresPushDeliveryStore.cs:271`) and no code in `server/`, `satellites/`, `client/`, `ui/`, `app/`, `wasm/` or `tests/` reads `.LastSuccessAt`; `git grep -n "last_success_at" -- '*.cs' '*.sql'` finds only the `DeviceColumns` list (`PushSql.cs:17`), the write (`PushSql.cs:99`), the baseline column (`0001_baseline.sql:676`), two Docker tests (`DeferredSessionAdoptionIntegrationTests.cs:298,302`) and the schema snapshot (`Snapshots/schema-catalog.txt:393`).
- Product need check (decision, binding): the only device-lifecycle rules in the code are token invalidation by the provider (`PushSql.InvalidateDevice`, `PushSql.cs:103-107`), eviction of the oldest devices beyond a per-member cap ordered by `updated_at` (`PushSql.TrimActiveDevices`, `PushSql.cs:143-153`) and erasure (`DataSubjectSql.Erasure.cs:89`). None needs a last-success timestamp, and `RetentionSql` does not read it. No stale-device pruning feature exists or is planned in `docs/execution/`. So: **delete, do not wire a reader**. Deleting also removes one `UPDATE push_device` round trip per accepted push from the satellite.
- Why a migration: the column is `NULL`-able with no default and no index or constraint (`0001_baseline.sql:676`), and after this change no statement references it. Leaving a column nothing writes is the very dead state this prompt removes, and the schema snapshot test would otherwise keep pinning it. Highest existing migration is `0019_retire_outbound_recall_job_kind.sql`, so the new one is `0020`. `push_device` has `FORCE ROW LEVEL SECURITY`, but `ALTER TABLE ... DROP COLUMN` needs no row access, so (unlike `0019`) no `NO FORCE` dance is needed.

**2. `InboundEventRecord.ReceivedAt` — delete the C# member only (the column and its SQL stay).**

- Declared `server/Nx.Domain/Omnichannel/InboundEventRecord.cs:29`; written by `OmnichannelDataReaderMapper.cs:118` (`GetFieldValueAsync<DateTimeOffset>(5, ct)`). No production read. Readers: the in-memory double `InMemoryOmnichannelStore.cs:420,436,464` (it emulates the SQL Messenger-media hold, `OmnichannelSql.cs:150,172`, with `ReceivedAt > now - IMessengerMediaEventStore.MessengerMediaHold`), and three test files only set it: `InboundEventProcessorTests.cs:439,567`, `OmnichannelInboundWorkerIsolationTests.cs:458`.
- The column `received_at` is real state: it orders and gates the claim (`OmnichannelSql.cs:150-151,172-175`) and has an index (`0001_baseline.sql:928,944`). It stays, and so do the `RETURNING ... e.received_at, ...` lists (`OmnichannelSql.cs:154,178`): do NOT renumber ordinals (see Constraints). The mapper simply stops reading ordinal 5.

**3. Store-interface methods with no production caller (sweep of every `I*` interface under `server/`, `satellites/`, `client/`; call sites searched in `server`, `satellites`, `client`, `ui`, `app`, `wasm`, `contracts` as `.Name`, including chained multi-line calls).**

Delete (verified: declaration, the Postgres implementation, doubles/tests only):

| Method | Evidence (no production call) | What goes with it |
|:--|:--|:--|
| `IDirectMessagePolicyStore.CanSendDirectMessageAsync` (`IDirectMessagePolicyStore.cs:32`) | `git grep -n CanSendDirectMessageAsync -- server satellites` prints only the interface, `PostgresDirectMessagePolicyStore.cs:69`, and the SQL use `:80`. Production decides stranger-DM permission inside the send precheck SQL (`ChatSql.Send.cs:24` reads `allow_stranger_messages`), not through this method. Only double caller: `InMemorySendPrecheckStore.cs:78`. | `ChatSql.CanSendDirectMessage` (`ChatSql.Contacts.cs:22-34`), the `["ChatSql.CanSendDirectMessage"]` entry of `SqlSmokeCatalog.ExplicitParameterTypes` (`SqlSmokeCatalog.cs:39`), the Postgres method. The double keeps the behaviour (see task 5). |
| `IConversationStore.ListConversationsAsync` (`IConversationStore.cs:20`) | Only declaration, `PostgresConversationStore.cs:33` and its statement `OmnichannelSql.ListConversations` (`OmnichannelSql.cs:727-733`, used only at `PostgresConversationStore.cs:45`). Test-only callers: `PostgresOmnichannelStoreIntegrationTests.cs:393`, `OmnichannelInboundContactTests.cs:77`, double `InMemoryInboxQueryStore.cs:158`. | the Postgres method, `OmnichannelSql.ListConversations`, the interface member. Production lists conversations with `ListConversationsForMemberAsync` (`IConversationStore.cs:29`) which stays. |

Keep, but make the debt machine-readable (allow-list with reason in the new guard; do NOT delete here): each is a test observation seam with heavy test fan-out that would need a larger Docker-only test rewrite:

- `INotificationOutboxStore.ListNotificationOutboxAsync` (whole interface, `INotificationOutboxStore.cs:18`; no production caller; read by `PostgresChatStoreIntegrationTests.cs:182,202`, `ChatRoomServiceTests.cs:271`, `MentionSendPathTests.cs:60,116,136,163`).
- `IRoutingSettingsStore.GetCycleAsync` (`IRoutingSettingsStore.cs:47`; no production caller; ~10 test sites in `RoutingServiceTests`, `RoutingSweepCharacterizationTests`, `RoutingStoreIntegrationTests`).
- `IPushDeliveryStore.ListActiveDevicesAsync` (`IPushDeliveryStore.cs:30`; production claims jobs and loads devices inside `ClaimPushJobsAsync`, `PostgresPushDeliveryStore.cs:65-125`; ~14 test sites in the push integration tests).

Verified NOT dead (do not touch): every other `I*Store` method in the sweep has a production call; the sweep's first pass flagged `IOrganizationUnitStore.*`, `IRoomInvitationStore.*`, `IRoomOverseeStore.ReadOverseeHistoryAsync` and the service-level `IMemberAdminService.*`, `IOrganizationSettingsService.GetChatSettingsAsync`, `IStorageService.CompleteUploadAsync`, `IStoredObjectInspector.HeadAsync` only because they are called through chained multi-line expressions (`OrganizationUnitService.cs:97,103,144,190,225`, `RoomInvitationService.cs:116,163`, `RoomOverseeService.cs:91`, `MemberAdminHandlers.cs:85,128`, `StorageService.cs:240`).

## Tasks

1. **Push device last-success.**
   - `PushDeviceRecord.cs`: delete `LastSuccessAt` and its XML doc (`:44-46`).
   - `IPushDeliveryStore.cs`: delete `MarkDeviceSuccessAsync` and its doc (`:44-45`).
   - `PostgresPushDeliveryStore.cs`: delete the `MarkDeviceSuccessAsync` method (`:177-179`) and the `LastSuccessAt = ...` initialiser (`:271`). Because the column is being dropped, the SELECT list must change too, so in `ReadDeviceAsync` the last initialiser becomes `InvalidatedAt = await reader.ReadNullableDateTimeOffsetAsync(11, ct)` (was `12`).
   - `PushSql.cs`: delete the `MarkDeviceSuccess` constant (`:96-101`) and `last_success_at, ` from `DeviceColumns` (`:17`) so the list is `... created_at, updated_at, invalidated_at`. All three statements that use `{DeviceColumns}` (`:47`, `:54`, `:122`) are read through the single `ReadDeviceAsync` (`PostgresPushDeliveryStore.cs:110,153,230`), so the ordinal change is made in exactly one place; confirm that with `git grep -n "DeviceColumns\|ReadDeviceAsync" -- server` before editing.
   - `PushDispatcher.cs`: in `case PushOutcome.Accepted:` keep `accepted = true;` and delete the `await _store.MarkDeviceSuccessAsync(...)` line (`:87`).
   - New `server/Nx.Infrastructure/Migrations/Scripts/0020_drop_push_device_last_success_at.sql`: two-line PPN Systems Apache-2.0 SQL header comment (copy from `0018_drop_quick_reply_topic.sql`), one comment line `-- Push device last-success tracking retired (prompt 219): written by the FCM satellite, never read. Drops the unused column. Idempotent.`, then `ALTER TABLE push_device DROP COLUMN IF EXISTS last_success_at;`. The csproj already embeds `Migrations\Scripts\*.sql` (`Nx.Infrastructure.csproj:20`): no csproj edit.
   - `BaselineSchemaMigrationTests.cs:75-76` (`EmbeddedMigrations_ExactlyTheKnownSet_ArePresent`): append `"Nx.Infrastructure.Migrations.Scripts.0020_drop_push_device_last_success_at.sql"` after the `0019` entry. `SqlMigrationRunnerHistoryIntegrationTests.cs:67-68` (`Migrate_EmptyDatabase_RecordsEveryKnownMigrationInOrder`): append `"0020_drop_push_device_last_success_at.sql"`. `Snapshots/schema-catalog.txt`: delete the single line `column | push_device.last_success_at timestamp with time zone notnull=false gen= ident= default= collation=-` (`:393`); change nothing else in that file.
   - `DeferredSessionAdoptionIntegrationTests.cs`: the file has no other test of a push-device write statement (`grep -n "InvalidateDevice\|TrimActive"` on it is empty on master), so do not just delete; convert the two `MarkDeviceSuccess` tests onto the surviving device write `InvalidateDevice` (`PushSql.cs:103-107`, parameters `$1` organization, `$2` device id, `$3` timestamp; production caller `PushDispatcher.cs:90`). `MarkDeviceSuccess_DeferredStore_SavesOneRoundTripVersusOpenAsync` (`:233-252`) becomes `InvalidateDevice_DeferredStore_SavesOneRoundTripVersusOpenAsync` with `PushSql.InvalidateDevice` and `_push.InvalidateDeviceAsync(_organizationA, _deviceA.Id)` (same `Bind` shape, `commit: true`); `MarkDeviceSuccess_OtherOrganization_ChangesNothing` (`:295-305`) becomes `InvalidateDevice_OtherOrganization_ChangesNothing`, counting `SELECT count(*) FROM push_device WHERE id = $1 AND invalidated_at IS NOT NULL;` before and after `_push.InvalidateDeviceAsync(_organizationB, _deviceA.Id)` and asserting equality. Keep the `ListActiveDevices_*` tests untouched.
   - FCM fakes: `tests/satellites/Nx.FCM.Tests/TestSupport.cs`: delete the `Succeeded` list (`:123`) and the `MarkDeviceSuccessAsync` method (`:194-198`). `DispatcherTests.cs:93` and `:132`: delete the two `Assert.Equal([good.Id], store.Succeeded);` lines; at `:132` the sibling assertions `Assert.Equal([Samples.Entry().Id], store.Sent)` and `Assert.Equal([dead.Id], store.Invalidated)` stay, and at `:93` add `Assert.Empty(store.Invalidated);` so the "good sibling is not invalidated" intent remains asserted.
2. **Inbound event `ReceivedAt`.**
   - `InboundEventRecord.cs`: delete `ReceivedAt` and its doc (`:27-29`).
   - `OmnichannelDataReaderMapper.cs:118`: delete the `ReceivedAt = ...` line only; do not change the other ordinals (6, 7, 8) or any SQL.
   - `InMemoryOmnichannelStore.cs`: the double keeps the receive time privately. Add `private readonly Dictionary<Guid, DateTimeOffset> _inboundReceivedAt = [];`, set `_inboundReceivedAt[eventId] = _time.GetUtcNow()` where the record is created (`:410-421`; generate the `Guid` into a local first), and at the two read sites (`:436`, `:464`) use `_inboundReceivedAt[e.Event.Id]` instead of `e.Event.ReceivedAt`. Behaviour of every double method must stay identical (the Messenger media hold tests in `tests/server/Nx.Host.Tests` rely on it).
   - `InboundEventProcessorTests.cs:439,567` and `OmnichannelInboundWorkerIsolationTests.cs:458`: delete the `ReceivedAt = DateTimeOffset.UnixEpoch,` initialiser line.
3. **`CanSendDirectMessageAsync`.** Delete the interface member and its XML doc (`IDirectMessagePolicyStore.cs:28-36`), the Postgres method (`PostgresDirectMessagePolicyStore.cs:67-87`, plus any `using` that becomes unused), the constant `ChatSql.CanSendDirectMessage` (`ChatSql.Contacts.cs:22-34`; do not touch `AreFriends` or the other statements) and the `SqlSmokeCatalog.cs:39` entry. Update the interface summary line if it still says the store decides sendability. Keep the double behaviour: in `InMemoryChatStore.Contacts.cs:59-76` turn `CanSendDirectMessageAsync` into a plain `public bool CanSendDirectMessage(OrganizationId organizationId, MemberId senderId, MemberId recipientId)` (same body, not on any interface, no `Task`), and in `InMemorySendPrecheckStore.cs` store the constructor's `directMessagePolicy` argument as `InMemoryChatStore` (`directMessagePolicy as InMemoryChatStore ?? throw new InvalidOperationException("InMemorySendPrecheckStore requires an InMemoryChatStore policy store.")`, mirroring the existing cast at `:71-72`) and call `chat.CanSendDirectMessage(...)` at `:76-79`. Keep the constructor signature `(IRoomStore, IDirectMessagePolicyStore, IMemberDirectoryReader)` so the ~9 call sites in tests do not change.
4. **`ListConversationsAsync`.** Delete the interface member (`IConversationStore.cs:20` and its doc), the Postgres method (`PostgresConversationStore.cs:32-61`) and `OmnichannelSql.ListConversations` (`OmnichannelSql.cs:727-733`). In `InMemoryOmnichannelStore.cs:935-949` keep the method as a plain public double method (it is still used by `InMemoryInboxQueryStore.cs:158` and `OmnichannelInboundContactTests.cs:77`, whose `_store` is the concrete `InMemoryOmnichannelStore`); it simply no longer implements an interface member, so remove nothing else there. `PostgresOmnichannelStoreIntegrationTests.cs:393`: delete the `Assert.Empty(... ListConversationsAsync(organizationB, 50))` line; isolation of `omni_conversation` stays asserted by the `s_tenantTables` runtime-role count loop (`:384-387`) and by the `GetConversationAsync(organizationB, ...)` null assertion on `:391`; `omni_conversation` is in `s_tenantTables` (`PostgresOmnichannelStoreIntegrationTests.cs:29`), so no further edit is needed.
5. **Structural lock (new file `tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs`).** Header, `namespace Nx.Architecture.Tests;`, `public sealed class StoreInterfaceCallerGuardTests`; use `RepositoryLayout.Root`, `RepositoryLayout.Relative` and `RepositoryLayout.Layers` (`RepositoryLayout.cs:23,36,42`). Do NOT edit `DeadCodeGuardTests.cs` or `Nx.Architecture.Tests.csproj` (other open PRs own them; the project already references `Nx.Domain`, `Nx.Abstractions` and `Nx.Infrastructure`, `Nx.Architecture.Tests.csproj:19-24`). Tests:
   - `PushDevice_HasNoLastSuccessTracking`: `typeof(Nx.Domain.Push.PushDeviceRecord).GetProperty("LastSuccessAt")` is null; `typeof(Nx.Abstractions.Persistence.Push.IPushDeliveryStore).GetMethod("MarkDeviceSuccessAsync")` is null; no `.cs` file under `server/` or `satellites/` contains `last_success_at` or `MarkDeviceSuccess`; the text of `server/Nx.Infrastructure/Migrations/Scripts/0020_drop_push_device_last_success_at.sql` contains `DROP COLUMN IF EXISTS last_success_at` and `push_device`.
   - `InboundEventRecord_HasNoReceivedAtMember`: `typeof(Nx.Domain.Omnichannel.InboundEventRecord).GetProperty("ReceivedAt")` is null.
   - `StoreInterfaceMethods_EachHaveAProductionCaller`: scan every `.cs` under `server/Nx.Abstractions/Persistence` (skip `bin`, `obj`) for `interface I\w+` declarations; after stripping `//` and `/* */` comments, extract each `Task`/`ValueTask`-returning member name with `(?m)^\s+(?:Task|ValueTask)\b.*?\s(?<name>\w+)\s*\(` (return types can be tuples/generics on the same line; sync members are out of scope). A name passes when ANY other `.cs` file whose first path segment is in `RepositoryLayout.Layers` (production layers, never `tests/`), other than the declaring interface file, contains the comment-stripped regex `\.\s*<name>\b` (member access, so implementation declarations do not count; chained multi-line calls do). Violations are reported as `Interface.Method` and the assertion message says "delete the method, its SQL and its double member, or add an allow-list entry with a reason". Allow-list (`Dictionary<string,string>`, key `Interface.Method`, mandatory non-blank reason, same pattern as `DeadCodeGuardTests.s_unreferencedAllowList`) holds exactly the three kept methods: `INotificationOutboxStore.ListNotificationOutboxAsync`, `IRoutingSettingsStore.GetCycleAsync`, `IPushDeliveryStore.ListActiveDevicesAsync`, each with the reason "test observation seam; production reads this state through <the production path from Findings 3>". A second assertion in the same test fails when an allow-listed method DOES have a production caller or no longer exists, so the list cannot rot.
   - `StoreInterfaceScanner_FlagsUncalledMethod_AndHonoursCallerAndAllowList`: run the scanner (factor it into an `internal static` helper inside the same file taking `(string Path, string Text)` pairs, as `DeadDeclarationScanner.FindUnreferenced` does) over synthetic sources: an interface with `Task FooAsync(int x);` and no caller is flagged; adding a production file containing `x.FooAsync(1);` clears it; the same call only in a path under `tests/` still flags it; a blank allow-list reason throws `ArgumentException`.
   - In the PR body state which of the three allow-listed methods have the largest test fan-out, as the coordinator's input for a follow-up.
6. Remove `using` directives and private fields that become unused so the build stays warning-free (`TreatWarningsAsErrors`).
7. Verification (below). In the PR body list each deleted member with its evidence, each Keep/allow-list item with its reason, and the correction that `MarkDeviceSuccessAsync` did have a (write-only) production caller.

## Constraints

- Follow `do-not-do`, `csharp-aot`, `identity-and-deployment`, `chat-domain`, `omnichannel`, `testing`, `review-gates`. Two-line PPN Systems Apache-2.0 header, explicit types (no `var`), `this.` on instance members in new code, no `Nx` type-name prefixes, never "Org". Hand-written SQL and `NpgsqlDataReader` mappers only.
- Plausible wrong fix 1: renumbering ordinals or editing SELECT/RETURNING lists to "match" `InboundEventRecord`. Only the push device mapper changes ordinals, and only because its column is dropped; the omnichannel `received_at` column and SQL stay.
- Wrong fix 2: editing `0001_baseline.sql` (applied migration; its checksum is recorded) instead of adding `0020`. Also wrong: `DROP COLUMN` without `IF EXISTS`, or touching `NO FORCE ROW LEVEL SECURITY` (not needed).
- Wrong fix 3: keeping `LastSuccessAt` and wiring a reader "so the satellite call is not wasted". No product feature reads it (Findings 1).
- Wrong fix 4: deleting the three allow-listed methods in this PR (their fan-out is mostly Docker-only tests the executor cannot run) or adding more entries than those three. If the new guard test flags any additional method not named in Findings 3, verify it with `git grep -n "\.<Name>" -- server satellites client ui app wasm`; if it truly has no production caller, report it as a blocker note in the PR body and add an allow-list entry with that evidence rather than deleting it.
- Wrong fix 5: making `IDirectMessagePolicyStore`/`IConversationStore` doubles lose behaviour. The double methods stay (as non-interface members); only the interface/Postgres/SQL side goes.
- No wire contract, opcode, golden manifest or `.csproj` change; the migration list tests and the schema snapshot are the only places that learn about `0020`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "LastSuccessAt|MarkDeviceSuccess|last_success_at" -- server satellites tests ':!server/Nx.Infrastructure/Migrations/Scripts/0001_baseline.sql' ':!server/Nx.Infrastructure/Migrations/Scripts/0020_drop_push_device_last_success_at.sql' ':!tests/architecture/Nx.Architecture.Tests/StoreInterfaceCallerGuardTests.cs'` prints nothing.
- [ ] `server/Nx.Infrastructure/Migrations/Scripts/0020_drop_push_device_last_success_at.sql` exists and its only statement is `ALTER TABLE push_device DROP COLUMN IF EXISTS last_success_at;`; `BaselineSchemaMigrationTests.EmbeddedMigrations_ExactlyTheKnownSet_ArePresent` lists exactly 16 migrations (the 15 existing plus the new one) ending with `0020_drop_push_device_last_success_at.sql`; `Snapshots/schema-catalog.txt` has no `push_device.last_success_at` line.
- [ ] `ReadDeviceAsync` reads `InvalidatedAt` from ordinal `11` and `PushSql.DeviceColumns` ends with `created_at, updated_at, invalidated_at`.
- [ ] `PushDispatcher.cs` in `case PushOutcome.Accepted:` contains no store call; `DispatcherTests.OneAcceptingDevice_MarksSent_AndInvalidatesDeadSibling` still asserts `Sent` and `Invalidated == [dead.Id]`.
- [ ] `git grep -n "ReceivedAt" -- server satellites tests/server/Nx.Host.Tests` prints nothing, and `git grep -n "received_at" -- server/Nx.Infrastructure/Persistence` still prints the unchanged SQL lines in `OmnichannelSql.cs`.
- [ ] `git grep -nE "CanSendDirectMessageAsync|ChatSql.CanSendDirectMessage|ListConversationsAsync|OmnichannelSql.ListConversations\b" -- server satellites` prints nothing; `git grep -n "ListConversationsAsync" -- tests` prints only the double and its two remaining readers (`InMemoryOmnichannelStore.cs`, `InMemoryInboxQueryStore.cs`, `OmnichannelInboundContactTests.cs`).
- [ ] `dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --filter "FullyQualifiedName~StoreInterfaceCallerGuardTests"` passes four tests: `PushDevice_HasNoLastSuccessTracking`, `InboundEventRecord_HasNoReceivedAtMember`, `StoreInterfaceMethods_EachHaveAProductionCaller` (allow-list holds exactly `INotificationOutboxStore.ListNotificationOutboxAsync`, `IRoutingSettingsStore.GetCycleAsync`, `IPushDeliveryStore.ListActiveDevicesAsync`) and the scanner self-test. Re-introducing `CanSendDirectMessageAsync` to `IDirectMessagePolicyStore` makes `StoreInterfaceMethods_EachHaveAProductionCaller` fail (confirm once locally by temporarily adding it, then revert).
- [ ] `git diff --stat` shows no `contracts/` file, no `wire-manifest.v1.txt`, no `.csproj`, no edit to `0001_baseline.sql`.
- [ ] All Verification build and test commands exit `0` with `0 Warning(s), 0 Error(s)`, apart from Docker-backed tests that cannot start locally (reported by name).

## Verification

```pwsh
# Run sequentially, never in parallel, target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
```

Docker-backed tests in `Nx.Application.Tests` and `Nx.Host.Tests` will fail to start locally; that is expected, CI runs them. Report which tests were skipped for lack of Docker and which ran.

## Out of scope

- Deleting `INotificationOutboxStore`, `GetCycleAsync`, `ListActiveDevicesAsync` (allow-listed above; follow-up prompt once their Docker-only tests can be rewritten against raw SQL).
- `SyncRoomResult.HeadSeq` / `GetRoomHeadSeq` (prompt 206 deferral, separate prompt), omnichannel delivery state, the agent-availability feature, `RetentionPassResult` members.
- Any new stale-device pruning feature, any reader for `last_success_at`.
- `ui/`, `client/`, `wasm/`, `app/`, `contracts/`, golden manifests, `DeadCodeGuardTests.cs`, `Nx.Architecture.Tests.csproj`, `.csproj` files, `0001_baseline.sql`.
