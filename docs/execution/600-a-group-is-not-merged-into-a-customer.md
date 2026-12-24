# 600: a group is not merged into a customer

**Type:** fix (server and client)
**Scope:** merging customers in the omnichannel inbox: groups, and customers the agent may not see.
**Depends on:** prompt 591 (PR 761). Start from an `origin/master` that contains `[exec/591]`.
**Declared paths:**
- `server/Nx.Application/Omnichannel/Inbox/InboxService.cs`
- `server/Nx.Abstractions/Persistence/Omnichannel/` (the merge method and its outcome only)
- `server/Nx.Infrastructure/Persistence/Omnichannel/InboxQuerySql.cs`, `PostgresInboxQueryStore.cs`
- `ui/Nx.UI.ViewModels/Workspace/Omnichannel/OmnichannelMergeViewModel.cs`, `CustomerInfoViewModel.cs`
- `ui/Nx.UI.Components/Views/Details/CustomerMergeView.axaml`, `IdentityCardView.axaml`
- `tests/server/Nx.Application.Tests/`, `tests/server/Nx.Server.TestDoubles/`, `tests/app/Nx.UI.Tests/`
- `.agents/skills/omnichannel/SKILL.md` (the contacts rule only)
- `docs/execution/600-a-group-is-not-merged-into-a-customer.md`

## Findings

1. A group conversation has its own contact, which carries the title of the group. Nothing refuses to merge it: `OmnichannelMergeViewModel.Rebuild` lists every contact of the loaded conversations, groups too, and the button is shown for an open group. `PostgresInboxQueryStore.TryMergeAsync` looks only at erasure.
2. After a group was merged into a person, the next group message gives the person the title of the group (review of PR 761), and the erasure or export of the person takes the group with it. Merging is final: the product has no way to undo it.
3. `CustomerChannelsViewModel` already leaves groups out when it offers to link a customer.
4. `InboxService.MergeContactsAsync` checks the permission only. `GetContactAsync` and `UpdateContactAsync` also check `CanSeeContactAsync`: a caller who sees none of the contact's conversations gets `NotFound`. So an agent who knows an id can fold a customer who is out of their sight into their own.
5. From the review of PR 761: when an agent clears a typed name and the provider name is empty, PostgreSQL keeps the shown name, `InMemoryOmnichannelStore` shows an empty one.

## Decided

- A contact that has a group conversation is neither survivor nor source of a merge: `Invalid`, and nothing is written. The server decides it under the locks the merge takes already, from the conversations of all roots, so that a group conversation that arrives meanwhile cannot slip in. Check the survivor's conversations too, and keep the lock order (conversations, then contacts, each in id order); say in the PR why no deadlock is possible.
- Survivor and every source must be visible to the caller by the rule of `CanSeeContactAsync`; otherwise `NotFound`, the same answer as for an unknown id. Checked before the merge starts; a change of assignment in between is accepted.
- The client offers no group as a candidate and does not show the merge for an open group. A contact with a group and a direct conversation is left out as well.
- Contacts that were merged with a group before stay as they are.
- The double follows PostgreSQL in all of this, and in finding 5.

## Definition of done

- [ ] On PostgreSQL and through the double: group as survivor, as source, as one of several sources, and behind an already merged id: `Invalid`, no row changed, no audit row. Two direct contacts merge as before.
- [ ] On PostgreSQL: a first group message that races the merge, in both orders, ends without a merged group and without a deadlock.
- [ ] A caller without the assign permission who sees only the survivor, or only some of the sources, gets `NotFound`, and nothing changes; with the permission, or when all are visible, it merges.
- [ ] A contact of another organization still answers `NotFound`.
- [ ] Through the workspace view model and the view: no group among the candidates, no merge button on an open group, both back on a direct conversation.
- [ ] Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D9, D14, D17. Skills `omnichannel`, `postgres-and-tenancy`, `avalonia-client`, `testing`.
- No migration and no wire change. Every query scoped by `organization_id`.

## Verification

`tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests`, `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, builds of `server/Nx.Host` and `app/Nx.Desktop`.

## Out of scope

- Undoing a merge, and repairing merges with a group that already happened.
