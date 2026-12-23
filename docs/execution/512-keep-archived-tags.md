# Prompt 512 — An archived tag stays on its conversations

> **Type:** `fix`
> **Scope:** `omnichannel`
> **Depends on:** nothing
> **Declared paths:**
> - `server/Nx.Application/Omnichannel/Tags/**`
> - `server/Nx.Abstractions/Omnichannel/ITagService.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/ITagStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresTagStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/TagSql.cs`
> - `server/Nx.Domain/Omnichannel/**` (only `TagRules`)
> - `tests/server/**`
> - `.agents/skills/omnichannel/SKILL.md` (only if a rule there becomes wrong)

Read the `omnichannel`, `postgres-and-tenancy`, `csharp-conventions` and `testing` skills first.

## Findings

1. Archiving a tag keeps its rows in `omni_conversation_tag`, and `TagService.SetConversationTagsAsync` says so: "An archived tag may stay attached but cannot be newly applied."
2. The app does not hold archived tags (`TagSessionService` drops them), so `RoomQuickLabelsViewModel.ToggleAsync` sends the full set of the active tags only. `TagSql.DeleteConversationTagsExcept` then deletes every row that is not in the request, the archived tag included. The next tag edit on a conversation silently loses the archived tag, and using the tag again later does not bring it back there.
3. The client cannot repair this: it does not know which archived tags a conversation carries by name, and an old catalogue in the client has the same effect. The server knows both.

## Tasks

1. `SetConversationTags` replaces the active tags only. An archived tag that is attached and missing from the request stays attached. An archived tag that is attached and named in the request stays too, as today; one that is not attached is still refused.
2. Decide it inside the write statement, in the same transaction, so a tag that is archived between the read and the write is kept as well. Do not decide it from the list read earlier.
3. The change push and the "nothing changed" test compare what is really stored, so a request that changes nothing visible sends no push.
4. The limit of 50 tags on a conversation: work out what the replies and pushes that carry tag ids can hold, and keep the stored total within it. If the kept archived tags would pass the limit, refuse as today's limit does. State the choice in the PR.
5. `BulkTag` removes a tag that is named in its remove list, archived or not. Leave that as it is, with a test, because it is the way to take an archived tag off a conversation.
6. The in-memory store of the tests follows the same rule as PostgreSQL.

## Constraints

- No contract, client or `wasm/` change. No migration unless a statement needs an index; then say why.
- Every statement keeps `organization_id`.
- No compatibility code for earlier behaviour.

## Definition of done

- [ ] Tests on the service: kept when missing from the request, kept when named, refused when new, back in use after the tag is used again, no push when nothing changed, the limit
- [ ] An integration test on PostgreSQL for the same rule, with a second organization that is not touched, and for a tag archived between the read and the write
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below that can run here exits `0`; the PR names what needs Docker

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests`, as `AGENTS.md` describes, with `--filter "Category!=Integration"` where there is no Docker.

## Out of scope

- Showing archived tags in the app
- Tags of the admin portal (prompt 508)
