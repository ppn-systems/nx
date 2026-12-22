# 425 — Inbox SQL sits next to the store that runs it

> **Type:** refactor
> **Scope:** server
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Infrastructure/Persistence/Omnichannel/**`
> - other files under `server/Nx.Infrastructure/` except `Persistence/Chat` and `Persistence/Identity`: only the name through which they reach a moved statement
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**`: only the same
> - `.agents/skills/postgres-and-tenancy/SKILL.md`, `.agents/skills/omnichannel/SKILL.md`: only where they say where these statements are

## Findings

- Verified: `OmnichannelSql.cs` has 956 lines and 96 constants: channel accounts, inbound events and their media, contacts and identities, conversations, messages, outbound jobs, message actions, and connector commands.
- Verified: the stores are already split by job (`PostgresInboundEventStore`, `PostgresOutboundJobStore`, `PostgresConnectorCommandStore`, `PostgresMessageActionStore` and others), and newer SQL is too (`TagSql`, `QuickReplySql`, `ConversationMarkerSql`, `GroupParticipantSql`). Only the oldest part is still one file.
- Verified: `SqlSmokeCatalog.cs` finds statements by class name ending in `Sql` and keys two lists by `Type.Field`, for example `OmnichannelSql.SetChannelAccountState`.
- Prompt 424 does the same for the chat and identity SQL on another branch and may change `SqlSmokeCatalog.cs` as well: keep edits there small.

## Tasks

1. Give each statement one home that follows the store using it: one SQL class per store or per small group of stores that share statements.
2. Column lists and fragments that several stores share live in one named place, once. Nothing is copied.
3. Delete a statement nobody uses, and name it in the PR.
4. `OmnichannelSql` goes if nothing sensible is left in it.

## Constraints

- No statement's text changes by a character, apart from a deleted one. No parameter, mapper or behaviour changes.
- Every guard and smoke test that covered a statement still covers it, with the same explicit parameter types.

## Definition of done

- [ ] The PR shows a check that the set of statement texts before and after is the same, apart from those deleted: compiled constant values compared, not source lines.
- [ ] The number of statements in the smoke catalog is given before and after, with the reason for any difference.
- [ ] No SQL file of the folder mixes the statements of unrelated stores.
- [ ] Every `Verification` command exits `0`. Without Docker add `--filter "Category!=Integration"` and say so.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The chat and identity SQL (prompt 424), store interfaces and any performance work.
