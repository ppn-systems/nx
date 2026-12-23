# 514 — The audit log records changes to tags, shared quick replies and other members' availability

> **Type:** feat
> **Scope:** server (omnichannel administration, audit read), contracts (audit enums), portal audit texts
> **Depends on:** PR 661 (prompt 506) merged; it rewrites the portal's audit screen
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/Audit/**`
> - `server/Nx.Application/Identity/AuditDetail.cs`, `server/Nx.Application/Omnichannel/Tags/**`, `server/Nx.Application/Omnichannel/QuickReplies/**`, `server/Nx.Application/Omnichannel/Routing/AgentAvailabilityService.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/{ITagStore,IQuickReplyStore,IAgentAvailabilityStore}.cs`, `server/Nx.Abstractions/Persistence/Identity/IIdentityAuditReader.cs`
> - audit read path: `server/Nx.Domain/Identity/AuditLogEntry.cs`, `server/Nx.Application/Identity/AuditLogService.cs`, `server/Nx.Handlers/Identity/AuditLogHandlers.cs`, `server/Nx.Handlers/Internal/IdentityWireMapper.cs`, `socket/Nx.Socket/Identity/ComplianceSocketClient.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/{PostgresTagStore,PostgresQuickReplyStore,PostgresAgentAvailabilityStore,TagSql,QuickReplySql}.cs` and the SQL file of the availability store
> - `server/Nx.Infrastructure/Persistence/Identity/{AuditLogSql,PostgresIdentityAuditReader}.cs`, `server/Nx.Infrastructure/Persistence/OrganizationUnits/PostgresOrganizationUnitStore.cs`
> - `wasm/Nx.Web.ViewModels/Screens/Audit*.cs`, `wasm/Nx.Web/Resources/Strings*.resx`, `wasm/Nx.Web/Components/AuditSentence.razor`
> - `tests/contracts/**`, `tests/server/**`, `tests/wasm/Nx.Web.Tests/**`

Read the `identity-and-privacy`, `omnichannel`, `postgres-and-tenancy`, `wire-and-handlers`, `admin-portal` and `testing` skills first.

## Findings

Read on `master` at `07668f89`.

1. `PostgresTagStore.UpsertAsync` / `SetArchivedAsync`, `PostgresQuickReplyStore.UpsertAsync` / `DeleteAsync` and `PostgresAgentAvailabilityStore.SetAvailabilityAsync` write no audit row. All of them can now be used from the admin portal and change what every agent sees; an administrator can lock another member out of the auto-distribution, and nobody can find out who did it.
2. `AuditLogSql.ListAuditLog` resolves the name of a target **member** when it reads. For a role, an organization unit or any other target the reader gets an id. `OrganizationUnitUpdated` and `OrganizationUnitDeleted` carry no detail, so the portal cannot say which unit.
3. `AuditAction.ChatMessageRemovedByModerator` (29) is written by the server but has no text in the portal; `AuditTextTests` lists it as an accepted gap.

## Tasks

1. New actions, numbered after the highest used number: tag created, tag changed, tag archived, tag restored; shared quick reply created, changed, deleted; availability of another member changed. New target kinds: tag, quick reply. For availability the target is the member, and the detail holds the new state as a number.
2. The row is written in the transaction of the change, with the member who did it. No row when nothing changed (archive an archived tag, save a tag or a reply with identical values, set the same state) and none when the change is refused.
3. A **personal** quick reply is not audited, nor is a member who changes the own availability, nor tags put on a conversation. These are daily work, not administration.
4. The detail follows the skill: ids and numbers, built by `AuditDetail`. No tag name, no title, no body, no shortcut. If an audit row is built in a store today, leave that as it is; do not copy the pattern.
5. When it reads, the server also resolves the current name of a role, an organization unit, a tag and a shared quick reply (its title), inside the same organization, and returns it where the target member's name goes today. Look first at how the reply carries that name; if a client could mistake it for a member, add a field instead. A target that no longer exists has an empty name. A quick reply that is personal gives no name.
6. The portal shows a sentence for every new action and for number 29, in both languages, with the name when there is one and a wording that reads well without it ("a deleted reply"). They get a mark (`AuditText.CategoryOf`) and appear in the filter list. After this no action the server writes is without a text: turn the accepted gap in `AuditTextTests` into a rule.
7. The list query must not become slower: only primary-key joins, one query per page. Give its plan or timing before and after in the PR if the environment can run it.

## Constraints

- `AuditAction` and `AuditTargetKind` numbers are stored: add, never renumber.
- `WireProtocol.Version` stays 1; there is no release yet. Update `wire-dto-manifest.v1.txt` and the other golden files the way the skill says.
- No migration, unless a check constraint on the audit table refuses the new numbers.
- PRs 667, 666 and 665 change other portal screens. Keep the resx edits grouped with the `Audit_` keys.

## Definition of done

- [ ] For each new action: a store or service test with the row, one without a row when nothing changed, one when refused, and one that the row disappears when the transaction fails
- [ ] A test with two organizations: a target id of the other organization gives no name
- [ ] A personal quick reply leaves no row and shows no title
- [ ] Both languages have every text, and a test fails when a future action lacks one
- [ ] Every command below exits `0`; integration tests that need Docker are named as not run here

## Verification

Build and test `tests/contracts/Nx.Contracts.Tests`, `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/wasm/Nx.Web.Tests` and `tests/architecture/Nx.Architecture.Tests`, one after the other, with the cloud switches of `AGENTS.md`.

## Out of scope

Version checks on role changes, a screen for the history of one tag, export of the audit log.
