# 424 — Chat and identity SQL sits next to the store that runs it

> **Type:** refactor
> **Scope:** server
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Chat/**`
> - `server/Nx.Infrastructure/Persistence/Identity/**`
> - other files under `server/Nx.Infrastructure/`: only the name through which they reach a moved statement
> - `tests/server/Nx.Application.Tests/**`: only the same
> - `.agents/skills/postgres-and-tenancy/SKILL.md`: only if it says where these statements are

## Findings

- Verified: `ChatSql.cs` has 613 lines and about 60 statements: rooms, membership, timeline, labels, preferences, moderation, search and the board. Five `ChatSql.*.cs` parts exist for other topics, so a reader has to guess in which file a statement is.
- Verified: `IdentitySql.cs` has 486 lines and about 60 statements for organizations, members, roles, device sessions, audit and the privacy notice.
- Verified: the stores are already split by job (`PostgresConversationLabelStore`, `PostgresRoomBoardStore`, `PostgresDeviceSessionStore` and others).
- Verified: `SqlSmokeCatalog.cs` in the tests names `ChatSql`. Read how it and any guard test find SQL before moving anything.

## Tasks

1. Give each statement one home that follows the store using it: one SQL class per store or per small group of stores that share statements. `ConversationMarkerSql`, `TagSql` and `InboxQuerySql` in `Omnichannel` are the existing pattern.
2. Statements and column lists that several stores share live in one named place, once. Nothing is copied.
3. Delete a statement nobody uses, and name it in the PR.
4. The remaining `ChatSql` and `IdentitySql` parts go if nothing sensible is left in them.

## Constraints

- No statement's text changes by a character, apart from a deleted one. No parameter, mapper or behaviour changes.
- Every guard and smoke test that covered a statement still covers it.

## Definition of done

- [ ] The PR shows a check that the set of statement texts before and after is the same, apart from those deleted: compiled constant values compared, not source lines.
- [ ] The number of statements in the smoke catalog is given before and after, with the reason for any difference.
- [ ] No SQL file of the two folders mixes the statements of unrelated stores.
- [ ] Every `Verification` command exits `0`. Without Docker add `--filter "Category!=Integration"` and say so.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The omnichannel SQL (open PR #553 changes it) and any performance work.
