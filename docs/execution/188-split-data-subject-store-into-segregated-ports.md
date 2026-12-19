# 188 — Split the 26-member `IDataSubjectStore` and the 773-line `PostgresDataSubjectStore` into four segregated ports and stores

> **Coordinator decisions (binding):**
> - One test double (`InMemoryDataSubjectStore`) implementing all four ports is approved.
> - Keep the test-only observation seams kept by prompt 113.
> - Never rebase: wherever this prompt says "rebase", merge origin/master instead.
> - 187 and 188 run in parallel with each other and with 182, 191, 192; stay out of their files. Never raise a budget (new budgets are fine); never write the abbreviation "Org"; no `Nx` type prefix.


> **Type:** refactor
> **Scope:** `server/Nx.Abstractions/Persistence/DataSubjects`, `server/Nx.Infrastructure/Persistence/DataSubjects` (+ `PostgresIdentityStores`), `server/Nx.Application/Identity` (data-subject services only), `server/Nx.Host/Program.cs` (the `identity.DataSubjects` arguments only), tests that name the old port
> **Depends on:** none. Independent of prompt 187 (no shared file). Prompts 182/183/185 do not touch any declared path; if `server/Nx.Host/Program.cs` changed on `origin/master` since this prompt was written, rebase and re-apply only the five argument substitutions in Task 5.
> **Branch:** `refactor/188-split-data-subject-store-into-segregated-ports`
> **Migration:** none (no SQL text changes, only which class issues it)
> **Contracts:** none
> **Declared paths:**
> - `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectStore.cs` (delete)
> - `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectRequestStore.cs` (new)
> - `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectStateReader.cs` (new)
> - `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectExportReader.cs` (new)
> - `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectErasureStore.cs` (new)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectStore.cs` (delete)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectRequestStore.cs` (new)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectStateReader.cs` (new)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectExportReader.cs` (new)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectErasureStore.cs` (new)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/PostgresDataSubjectStores.cs` (new holder)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/DataSubjectRows.cs` (new, shared internal helpers)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/DataSubjectSql.cs` (make `partial`, keep requests/state/shared constants)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/DataSubjectSql.Export.cs` (new partial)
> - `server/Nx.Infrastructure/Persistence/DataSubjects/DataSubjectSql.Erasure.cs` (new partial)
> - `server/Nx.Infrastructure/Persistence/Identity/PostgresIdentityStores.cs` (property type of `DataSubjects`)
> - `server/Nx.Application/Identity/DataSubjectService.cs`, `DataSubjectJobRunner.cs`, `DataSubjectExportBuilder.cs`, `DataSubjectErasureRunner.cs`, `MemberAdminService.cs` (constructor parameter types and the field uses they imply)
> - `server/Nx.Host/Program.cs` (the `identity.DataSubjects` arguments, lines 277, 279, 365-367, only)
> - `tests/server/Nx.Server.TestDoubles/InMemoryDataSubjectStore.cs` (implemented-interface list only)
> - `tests/server/Nx.Application.Tests/DataSubjectServiceTests.cs`, `DataSubjectJobRunnerTests.cs`, `DataSubjectExportBuilderTests.cs`, `DataSubjectErasureRunnerTests.cs`, `PostgresDataSubjectIntegrationTests.cs` (constructor call sites and `store.DataSubjects.` member access only)
> - `tests/server/Nx.Host.Tests/DataSubjectWebSocketIntegrationTests.cs`, `DataSubjectWorkerTests.cs`, `MemberAdminWebSocketIntegrationTests.cs`, `IdentityConnectionRulesWebSocketIntegrationTests.cs`, `ResumeStormWebSocketIntegrationTests.cs` (only where the build requires a constructor/argument change; plus the text guard in `DataSubjectWebSocketIntegrationTests.ProductionComposition_WiresServiceAndWorker`)
> - `tests/architecture/Nx.Architecture.Tests/DataSubjectPersistenceStructureTests.cs` (new)
> - `docs/execution/188-split-data-subject-store-into-segregated-ports.md`
>
> Not declared, do not edit: `contracts/**`, `Migrations/**`, `DataSubjectExportRows.cs`, `DataSubjectRequest.cs`, `DataSubjectSettings`, `DataSubjectWorker.cs`, `Nx.Host/Startup.cs`, `Directory.*.props`, `Nx.sln`, the omnichannel/chat/role files owned by prompts 182, 183, 185.

## Context

The owner asked for SOLID/SRP clean-up of `server/`. The repository already settled the convention for persistence in prompts 38, 39 and 51: one port per store class, ports small and non-composite, enforced by `ChatPersistenceStructureTests`. The data-subject (PDP export/erasure) store, added later by prompt 165, never followed it: a single `IDataSubjectStore` mixes four unrelated roles (request queue lifecycle, subject state reads, export reads, erasure writes), and each Application consumer depends on all of it though it uses a slice. This prompt applies the existing convention; it changes no SQL text, no behaviour and no wire format.

## Findings

- Verified: `server/Nx.Abstractions/Persistence/DataSubjects/IDataSubjectStore.cs` declares 26 methods (`GetMemberStateAsync`, `GetContactStateAsync`, `IsMemberErasedAsync`, `IsOrganizationOnLegalHoldAsync`, `InsertAsync`, `GetAsync`, `ListAsync`, `ClaimNextAsync`, `SaveAsync`, `GetExportProfileAsync`, `ListExportMembershipsAsync`, `ListExportMessagesAsync`, `ListExportAttachmentsAsync`, `ListExportAuditEventsAsync`, `ListExportAcknowledgementsAsync`, `ListExportSessionsAsync`, `EnsureExportObjectAsync`, `CompleteExportAsync`, `ListExpiredExportsAsync`, `QueueObjectDeletionAsync`, `ScrubMemberAsync`, `DeleteMemberRelationsBatchAsync`, `RemoveMemberOrganizationUnitAssignmentsBatchAsync`, `QueueMemberProfileObjectsAsync`, `ScrubContactAsync`, `BlankInboundMessagesBatchAsync`); the chat ports are capped at 9 by `ChatPersistenceStructureTests.ChatPersistencePorts_StaySegregated` (`if (methods > 9)`).
- Verified: consumers each use a slice. `DataSubjectExportBuilder.cs` calls only the seven `GetExportProfileAsync`/`ListExport*` readers (`_store.` at its lines 61-190); `DataSubjectErasureRunner.cs` calls `SaveAsync` (3x), `IsOrganizationOnLegalHoldAsync` (2x), `ScrubMemberAsync`, `DeleteMemberRelationsBatchAsync`, `RemoveMemberOrganizationUnitAssignmentsBatchAsync`, `QueueMemberProfileObjectsAsync`, `ScrubContactAsync`, `BlankInboundMessagesBatchAsync`; `MemberAdminService.cs` calls only `IsMemberErasedAsync` (field `IDataSubjectStore? _dataSubjects`, line 39); `DataSubjectService.cs` calls `GetAsync`, `ListAsync`, `InsertAsync`, `GetMemberStateAsync`, `GetContactStateAsync`, `IsOrganizationOnLegalHoldAsync`; `DataSubjectJobRunner.cs` calls `GetAsync`, `ClaimNextAsync`, `SaveAsync`, `CompleteExportAsync`, `EnsureExportObjectAsync`, `ListExpiredExportsAsync`, `QueueObjectDeletionAsync`, `IsMemberErasedAsync`.
- Verified: `PostgresDataSubjectStore.cs` is 773 lines, the largest store in `server/Nx.Infrastructure`; `DataSubjectSql.cs` is 443 lines (45 constants). Shared private helpers at the end of the store: `ReadRowsAsync<T>` (generic list reader, ~line 689), `MapProfile`, `IsTerminal`, `UuidParameter`, `ReadFlagAsync`, `Map` (request row mapper).
- Verified: the only construction sites are `PostgresIdentityStores.cs:62` (`this.DataSubjects = new PostgresDataSubjectStore(dataSource)`), the in-memory double `tests/server/Nx.Server.TestDoubles/InMemoryDataSubjectStore.cs:19`, and test fixtures; the production wiring passes `identity.DataSubjects` at `server/Nx.Host/Program.cs:277` (`MemberAdminService`), `:279` (`DataSubjectService`), `:365` (`DataSubjectJobRunner`), `:366` (`DataSubjectExportBuilder`), `:367` (`DataSubjectErasureRunner`).
- Suspected, not acted on: `DataSubjectRequest.StartedAt` is written only by the row mapper (`PostgresDataSubjectStore.cs:765`) and never read; left alone because it is a persisted column also selected by SQL.

## Tasks

1. **Four ports** in `server/Nx.Abstractions/Persistence/DataSubjects/` (namespace `Nx.Abstractions.Persistence.DataSubjects`, 2-line header, members and XML docs copied verbatim from `IDataSubjectStore`):
   - `IDataSubjectRequestStore` (9 methods): `InsertAsync`, `GetAsync`, `ListAsync`, `ClaimNextAsync`, `SaveAsync`, `CompleteExportAsync`, `ListExpiredExportsAsync`, `EnsureExportObjectAsync`, `QueueObjectDeletionAsync`.
   - `IDataSubjectStateReader` (4): `GetMemberStateAsync`, `GetContactStateAsync`, `IsMemberErasedAsync`, `IsOrganizationOnLegalHoldAsync`.
   - `IDataSubjectExportReader` (7): `GetExportProfileAsync`, `ListExportMembershipsAsync`, `ListExportMessagesAsync`, `ListExportAttachmentsAsync`, `ListExportAuditEventsAsync`, `ListExportAcknowledgementsAsync`, `ListExportSessionsAsync`.
   - `IDataSubjectErasureStore` (6): `ScrubMemberAsync`, `DeleteMemberRelationsBatchAsync`, `RemoveMemberOrganizationUnitAssignmentsBatchAsync`, `QueueMemberProfileObjectsAsync`, `ScrubContactAsync`, `BlankInboundMessagesBatchAsync`.
   Delete `IDataSubjectStore.cs`.
2. **Four stores + holder** in `server/Nx.Infrastructure/Persistence/DataSubjects/`: `PostgresDataSubjectRequestStore`, `PostgresDataSubjectStateReader`, `PostgresDataSubjectExportReader`, `PostgresDataSubjectErasureStore`, each `public sealed class`, each implementing exactly one port, each with the same `NpgsqlDataSource` constructor shape as today. Method bodies move byte-for-byte from `PostgresDataSubjectStore` (only `_dataSource` access and helper references change). Put the helpers used by more than one class (`ReadRowsAsync<T>`, `UuidParameter`, `ReadFlagAsync`, `Map`, `MapProfile`, `IsTerminal`) in `internal static class DataSubjectRows` (new file); a helper used by one class stays private in that class. Add `public sealed class PostgresDataSubjectStores` with get-only properties `Requests`, `State`, `Exports`, `Erasure` (types: the four stores) built from one `NpgsqlDataSource`, mirroring `PostgresIdentityStores`. Change `PostgresIdentityStores.DataSubjects` to type `PostgresDataSubjectStores`. Delete `PostgresDataSubjectStore.cs`.
3. **Split the SQL constants without editing their text.** Make `DataSubjectSql` `internal static partial class`; keep request, state and shared (`Columns`, ...) constants in `DataSubjectSql.cs`; move the export constants (`GetExportProfile` ... `ListExportSessions`) to `DataSubjectSql.Export.cs` and the erasure constants (`ScrubMember` ... `DeleteMemberReactions`) to `DataSubjectSql.Erasure.cs`. Verify with `git diff --stat -M` that moved lines are identical (no `-`/`+` pair differs except file).
4. **Narrow the Application consumers** (constructor parameter and field types only; method bodies unchanged apart from the field they call):
   - `DataSubjectExportBuilder(IDataSubjectExportReader reader, TimeProvider)`.
   - `DataSubjectErasureRunner(IDataSubjectRequestStore requests, IDataSubjectStateReader state, IDataSubjectErasureStore erasure, ISessionRealtimeControl realtimeControl, TimeProvider)`.
   - `DataSubjectJobRunner(IDataSubjectRequestStore requests, IDataSubjectStateReader state, DataSubjectExportBuilder, DataSubjectErasureRunner, IStoredObjectWriter, TimeProvider, DataSubjectSettings, ILogger)`.
   - `DataSubjectService(IDataSubjectRequestStore requests, IDataSubjectStateReader state, ...existing remaining parameters unchanged and in the same order)`.
   - `MemberAdminService`: parameter and field become `IDataSubjectStateReader? dataSubjects` (still optional).
5. **Composition.** In `Program.cs` replace `identity.DataSubjects` per consumer: `MemberAdminService` -> `identity.DataSubjects.State`; `DataSubjectService` -> `identity.DataSubjects.Requests, identity.DataSubjects.State`; `DataSubjectJobRunner` -> `identity.DataSubjects.Requests, identity.DataSubjects.State`; `DataSubjectExportBuilder` -> `identity.DataSubjects.Exports`; `DataSubjectErasureRunner` -> `identity.DataSubjects.Requests, identity.DataSubjects.State, identity.DataSubjects.Erasure`. Update `DataSubjectWebSocketIntegrationTests.ProductionComposition_WiresServiceAndWorker` so its third `Assert.Contains` matches the new text (for example `"identity.DataSubjects.State),"`); the first two assertions (`dataSubjectFactory:`, `new DataSubjectWorker(`) stay.
6. **Test double.** `InMemoryDataSubjectStore` stays one class; change only its base list to `IDataSubjectRequestStore, IDataSubjectStateReader, IDataSubjectExportReader, IDataSubjectErasureStore`. Fixtures pass that single instance for every narrowed parameter. In `PostgresDataSubjectIntegrationTests` change `store.DataSubjects` (type `PostgresDataSubjectStores`) uses to the right sub-store (`.Requests`, `.State`, `.Exports`, `.Erasure`) following the member groups above; no assertion changes.
7. **New structure test** `tests/architecture/Nx.Architecture.Tests/DataSubjectPersistenceStructureTests.cs` (copy the helper style of `ChatPersistenceStructureTests`: `AssemblyNamed`, `IsCounted`, `RepositoryLayout`):
   - `DataSubjectStores_ImplementExactlyOneDataSubjectPort`: every public non-static `Postgres*` class in namespace `Nx.Infrastructure.Persistence.DataSubjects` except `PostgresDataSubjectStores` implements exactly one interface from `Nx.Abstractions.Persistence.DataSubjects`; assert the count is `>= 4`; assert no type named `PostgresDataSubjectStore` or `IDataSubjectStore` exists (build the names with string concatenation like `ChatPersistenceStructureTests` does so the test source does not contain the removed names).
   - `DataSubjectPorts_StaySegregated`: every interface in namespace `Nx.Abstractions.Persistence.DataSubjects` declares at most 9 methods; assert at least 4 were checked.
   - `DataSubjectStoreFiles_StayWithinMeasuredBudget`: each of the four store files and `DataSubjectSql*.cs` stays within `lines <= N`, where N is the measured line count of that file rounded up to the next multiple of 10 (write each N literally, and each must be `<= 330` for stores and `<= 300` for SQL files; if a measured file exceeds that, split the helper, do not raise the cap).

## Constraints

- `csharp-aot`, `do-not-do`: hand-written Npgsql, no Dapper/ORM/reflection, explicit types, `this.` on instance members, 2-line header, no `System.Security.Cryptography`, "Organization" never abbreviated. Every statement keeps its `organization_id` scoping through `OrganizationDbSession` (`identity-and-deployment`); the move must not widen any query or drop the forced-RLS session.
- The plausible wrong fix: leaving `IDataSubjectStore` as an umbrella interface that inherits the four ports "for convenience". That keeps every consumer able to depend on everything and defeats the split. Delete it.
- Do not change SQL text, column order, parameter order, phase/idempotency logic or batch sizes; `PostgresDataSubjectIntegrationTests` must pass without assertion edits.
- Do not add new members to any port.
- Stay strictly inside `Declared paths`; a test file outside the list that fails to compile is a blocker issue, not an ad-hoc edit.

## Definition of done

- [ ] `git grep -nwE "IDataSubjectStore|PostgresDataSubjectStore" -- server tests satellites` returns zero hits except the two string-concatenation lines in `DataSubjectPersistenceStructureTests` (which do not contain the full names).
- [ ] `IDataSubjectRequestStore` declares 9 methods, `IDataSubjectStateReader` 4, `IDataSubjectExportReader` 7, `IDataSubjectErasureStore` 6 (sum 26 declarations equal to the old interface's), and each `Postgres*` store class implements exactly one of them.
- [ ] `DataSubjectErasureRunner`, `DataSubjectExportBuilder`, `DataSubjectJobRunner`, `DataSubjectService` and `MemberAdminService` no longer reference a type that declares more than 9 members from this namespace (`DataSubjectPorts_StaySegregated` passes).
- [ ] No file under `server/Nx.Infrastructure/Persistence/DataSubjects/` exceeds 330 lines (stores) / 300 lines (SQL partials); `PostgresDataSubjectStore.cs` (773 lines) no longer exists.
- [ ] `DataSubjectWebSocketIntegrationTests.ProductionComposition_WiresServiceAndWorker` passes against the new `Program.cs` text.
- [ ] `PostgresDataSubjectIntegrationTests`, `DataSubjectServiceTests`, `DataSubjectJobRunnerTests`, `DataSubjectExportBuilderTests`, `DataSubjectErasureRunnerTests`, `DataSubjectWorkerTests`, `DataSubjectWebSocketIntegrationTests`, the new `DataSubjectPersistenceStructureTests` and `LayerDependencyTests` pass.
- [ ] No existing architecture budget is raised or edited; the three new budgets are the only additions.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` / all tests passed.

## Verification

```pwsh
# Run sequentially, never in parallel, never against Nx.sln:
dotnet build server/Nx.Abstractions/Nx.Abstractions.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~DataSubject|FullyQualifiedName~MemberAdmin"
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "FullyQualifiedName~DataSubject|FullyQualifiedName~MemberAdmin|FullyQualifiedName~IdentityConnectionRules|FullyQualifiedName~ResumeStorm"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(`PostgresDataSubjectIntegrationTests` needs Docker/Testcontainers; run it where Docker is available, otherwise state that CI covers it.)

## Out of scope

- Behaviour or SQL changes, retention/erasure policy changes, removing `DataSubjectRequest.StartedAt`.
- `IPushDeliveryStore` (job queue plus device registry, also consumed by the FCM satellite) and other multi-role ports; separate prompts.
- Splitting `InMemoryDataSubjectStore` (one double implementing four ports is fine).
- Any packet, opcode or contract change.
