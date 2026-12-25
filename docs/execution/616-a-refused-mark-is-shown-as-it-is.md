# 616 — a pin, mute or unread mark that Zalo did not take is shown as it is, and large accounts are read whole

- **Type:** fix
- **Scope:** server SQL (conversation markers)
- **Depends on:** none
- **Declared paths:**
  - `server/Nx.Infrastructure/Persistence/Omnichannel/ConversationMarkerSql.cs`
  - `server/Nx.Infrastructure/Persistence/Omnichannel/ConversationMarkerPullSql.cs`
  - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresConversationMarkerPushStore.cs`
  - `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresConversationMarkerPullStore.cs`
  - `server/Nx.Abstractions/Persistence/Omnichannel/IConversationMarker*.cs` (documentation only)
  - `satellites/Nx.Connector.Zalo/Runtime/ZaloConversationMarkerPuller.cs` (only if needed)
  - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Server.TestDoubles/**`, `tests/satellites/Nx.Connector.Zalo.Tests/**`

## Findings (read on `origin/master` 9ced957b; nothing was reproduced)

Both only matter with `NX_ZALO_CONVERSATION_MARKER_SYNC` on; it is off by default.

1. **A reverted mark is told to nobody.** When the connector gives up on an intent, `ConversationMarkerSql.Revert` puts the old value back without a notification. Apps keep showing the refused state until they load the list again; after a reverted unmute the app says "not muted" while the server still holds back push for every assignee. `ConversationMarkerPullSql.ApplyPulled` does announce its change on `nx_omni_marker_changed`, which `OmnichannelEventRelay` turns into an event.
2. **Beyond 5000 conversations the newest are left out.** `ReadStates` takes the first 5000 by id, ids are version 7, so the newest conversations of a large account are never compared with Zalo, and nothing is logged.

## Decided

- `Revert` announces the row it changed in the same statement, ids only, like `ApplyPulled`. An intent overtaken by a newer one changes nothing and announces nothing, as today.
- The pull reads all conversations of the account, in keyset pages by `provider_thread_id` over `ux_omni_conversation_thread` (amended by the decision on issue #793; by id would read other accounts' rows) inside one transaction. The read time given to the guard is that of the first page, so a mark a member sets while the pages are read is never overwritten. No page may miss or repeat a conversation when one is created meanwhile; one created meanwhile may wait for the next pull, and one erased meanwhile is never returned twice.
- No migration, no new index unless the plan of a page shows that it reads more than its page; if so, stop and report it.

## Definition of done

- [ ] PostgreSQL tests: the revert of each kind notifies once with ids only, after the commit, on the channel the relay listens to; an overtaken revert is silent; the other organization's rows stay untouched and unannounced.
- [ ] PostgreSQL test with more conversations than one page (make the page size injectable for tests, not the test huge): all are returned once, in particular the newest; a mark written between two pages wins over the pull.
- [ ] Each test fails when its production line is reverted. Run them against a local PostgreSQL and say which version.

## Verification

`Nx.Application.Tests` (with PostgreSQL), `Nx.Connector.Zalo.Tests`, `Nx.Architecture.Tests`.

## Out of scope

Telling the member why a mark was refused, syncing Zalo labels, a switch per account.
