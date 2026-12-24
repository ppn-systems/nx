# 583: no customer alert for a member who may no longer read customers

**Type:** fix (access, push)
**Scope:** who gets a push row about a customer conversation.
**Depends on:** nothing open. Prompt 578 (branch `fix/578-nothing-owed-for-a-gone-room`) changes the claim of push rows, not this selection.
**Declared paths:**
- `server/Nx.Infrastructure/Persistence/Omnichannel/CustomerPushSql.cs`, `CustomerPushSessionQueries.cs`
- `server/Nx.Infrastructure/Persistence/Identity/` (only to reuse the statements and mappers that read a member's roles)
- `server/Nx.Domain/Identity/` (only if the composition of a member's permissions has to move there to be shared), `server/Nx.Application/Identity/` (the present composer, if it is moved)
- `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Domain.Tests/` if it exists
- `docs/execution/583-no-customer-alert-without-access.md`

## Findings

1. `CustomerPushSql.ListMessageRecipients` and `ListAssignmentRecipients` take every assignee that is active and not erased. Neither they nor `CustomerPushSessionQueries` look at `omnichannel.conversation.read`. Delivery (`PushSql.ListActiveDevicesForMembers`) checks only that the session is live, and `Nx.FCM` knows no roles.
2. No role change touches `omni_conversation.assignee_member_ids`. A member who is moved out of customer care by taking the role away stays assigned, and the phone goes on saying that a customer wrote, for each old conversation. Opening it is refused.
3. The same holds for a member who is assigned without the permission: `SetAssigneesAsync` checks only that the member is active.
4. The live path does check it (`ConversationAudienceFanOut`, `HasPermission(OmnichannelConversationRead)`). Prompt 556, which introduced these pushes, leaves out locked and erased members and does not mention a lost permission.

## Decided

- The filter is applied when the row is queued, in the same transaction, for both reasons (`CustomerMessage`, `ConversationAssigned`).
- It uses the member's effective permissions as the rest of the server composes them: the assigned roles with their end time at `now`, the organization's compiled roles, and the fallback from the stored role when there are no assignments (`MemberPermissionResolver.ComposeEffectivePermissions`). One implementation, shared; not a second rule in SQL.
- Not from `member.capabilities`: that summary has no bit for reading, so a role that may only read would be dropped, and it goes stale when a role ends by time.
- The assignee list is not changed, and assigning is not refused.
- The usual case is one or two assignees; the added reads are one round trip for all candidates, and none when there is no candidate. Keep the lock order written in the skill: read roles without locking them.

## Definition of done

- [ ] PostgreSQL tests through the real store calls (an incoming customer message; an assignment): of two assignees only the one who may read gets a row.
- [ ] A role that ends by time: a row before its end, none after.
- [ ] A custom role that holds only the read permission gets the row. A member without role assignments is judged by the fallback, in both directions.
- [ ] A second organization's role with the same name does not count.
- [ ] Existing tests seed a role for members who are to be alerted instead of loosening an assertion.
- [ ] The number of statements for a message with no assignee does not grow (say how you checked).
- [ ] Each rule above fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D9, D10, D14, D17. Skills `postgres-and-tenancy`, `identity-and-privacy`, `omnichannel`, `testing`. Push rows keep ids and a reason only.

## Verification

`tests/server/Nx.Application.Tests`, `tests/architecture/Nx.Architecture.Tests`. Say which tests need Docker and did not run.

## Out of scope

- Taking the member off the conversation; the open client of such a member; checking again at delivery; escalation and routing.
