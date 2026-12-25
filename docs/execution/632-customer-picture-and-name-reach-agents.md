# 632 — A customer's picture and name reach the agents as soon as they are known

- Type: `fix(omnichannel)`
- Scope: the Zalo connector's profile check, the contact store, the host relay
- Depends on: nothing. 631 (client) runs in parallel and shares no path.
- Declared paths:
  - `satellites/Nx.Connector.Zalo/Media/ZaloAvatarRefresher.cs`, `satellites/Nx.Connector.Zalo/Inbound/ZaloInboundMapper.cs`, `satellites/Nx.Connector.Zalo/Internal/Logging.cs`, `satellites/Nx.Connector.Zalo/Media/ZaloMediaRehoster.cs`, `satellites/Nx.Connector.Zalo/Program.cs`
  - `satellites/Nx.Satellites.Runtime/**` only for the failure kind of a re-hosted file
  - `server/Nx.Application/Omnichannel/**`
  - `server/Nx.Infrastructure/Persistence/Omnichannel/**`
  - `server/Nx.Host/Omnichannel/**`
  - `tests/satellites/**`, `tests/server/**`, `tests/common/**`
  - `docs/execution/632-customer-picture-and-name-reach-agents.md`

## Findings (master bd2cbf21; the owner sees no customer picture with 0.0.5)

1. `PostgresContactAvatarStore.SetContactAvatarAsync` writes `omni_contact.avatar_object_id` from the connector process and tells nobody. The connector writes it after the message was published, so every open client keeps the initials until something else republishes the conversation.
2. `PostgresInboundMessageStore` updates the customer's name (`UpdateContactCustomerName`) but sets `contactChanged` for a detected phone only. `InboundMessageFanOut` then publishes no contact change for a new name.
3. A conversation that starts with a message the account's owner sent from the phone gets a contact named after the provider's thread id (`EnsureContactAsync`). `ZaloInboundMapper` queues a profile check only for messages that are not the account's own, so the contact stays a number without a picture until the customer writes.
4. `ZaloAvatarRefresher.ProcessAsync` stamps the contact as checked for 7 days for every outcome except `retry`, also for `failed` (provider error, download refused, storage down).
5. The log line 5218 says `failed` for every cause, so an operator cannot tell a refused host from a storage fault.

## Decided

1. The write of a picture announces the contact in the same transaction with `pg_notify('nx_omni_contact', '<organization>:<contact>')` from the store's SQL: no trigger and no migration. `OmnichannelEventRelay` listens to it and publishes the contact through the path that exists (`PublishChannelContactChangedAsync`), with the usual audiences. A notification lost while the host is down is acceptable: clients read the row on their next sync.
2. A changed name publishes the contact too, when the update changed a row. The first message of a new conversation publishes nothing extra.
3. The account's own message in a direct thread queues the profile check too. The profile's name replaces the contact's name only while that name is still the thread id of one of its identities or empty; it never touches a name an agent set or one the customer's messages gave. The 7-day gate stays, so there is at most one provider call per contact in that time, as now (D16).
4. After `failed` the next check of the contact may run 10 minutes later, then 1 hour, then 6 hours, then 24 hours, started by its next message and by no timer of its own. `no_avatar`, `unchanged` and `updated` keep the 7 days.
5. The outcome in 5218 names the cause from a closed set (provider, host refused, too large, type refused, download, storage). Never a URL, a name or a provider id.
6. Nothing here names a platform outside the connector (D15).

## Definition of done

1. A store test against PostgreSQL: the notification arrives after commit and not after a rollback, with the right organization; a contact of another organization is untouched.
2. A relay test: the notification leads to one contact publish to the right audience; a malformed payload and an unknown contact are ignored without stopping the listener.
3. Tests for each branch of decisions 2 to 5, with a fake clock for the waits; the name rule on real SQL including a merged contact and an agent's override.
4. An erased contact gets neither picture nor name back from a check that was already queued.
5. If the `Zalo.Net` profile answer or its picture host does not fit what `ZaloMediaOptions.DefaultHostSuffixes` allows, say so in the PR with the evidence; do not widen the list on a guess.

## Constraints

- No migration, no wire change, no new package, no new environment variable. Host log event ids: look for the next free ones.
- Lock order: conversation, then contact. The connector's write locks the contact only.

## Verification

`Nx.Application.Tests`, `Nx.Host.Tests`, the Zalo connector's tests and `Nx.Architecture.Tests`, each with its result. Install a local PostgreSQL by apt for the integration tests and say what still needs Docker.

## Out of scope

Pictures of members of a provider group, Messenger pictures, showing the picture (631).
