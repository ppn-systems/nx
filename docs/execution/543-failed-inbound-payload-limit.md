# 543 — An inbound event that failed does not keep its content for ever

> **Type:** fix
> **Scope:** omnichannel
> **Depends on:** 542
> **Declared paths:**
> - `docs/execution/543-failed-inbound-payload-limit.md`
> - `server/Nx.Host/Omnichannel/**`
> - `server/Nx.Abstractions/Persistence/Omnichannel/IInboundEventStore.cs`
> - `server/Nx.Infrastructure/Persistence/Omnichannel/InboundEventSql.cs`, `server/Nx.Infrastructure/Persistence/Omnichannel/PostgresInboundEventStore.cs`
> - `tests/server/**`, `tests/satellites/**`

## Findings

1. `InboundPayloadRedactor` empties the payload of a processed event after 24 hours, because names, message text and platform ids must not outlive their purpose. The query asks for `processed_at IS NOT NULL`. An event that was dead-lettered never gets that value, so its payload, a customer's name and message among it, stays for ever. Only the erasure of that contact removes it, and an event that failed may belong to no contact.
2. No tool retries a dead-lettered event. The payload serves only a person who looks into the failure, and for that a limited time is enough.
3. While the payload names a media object the sweep of prompt 537 leaves that object alone, and it looks back 30 days only. An object named by a dead-lettered event is therefore never deleted. If the payload is emptied well before the 30 days are over, the sweep takes the object as it takes any other.

## Tasks

1. The payload of a dead-lettered event is emptied 14 days after `dead_lettered_at`, in the pass that already exists: same batches, same interval, the error code and the provider key stay, and the event is still counted as dead-lettered.
2. The content of such an event exists nowhere else. An organization under legal hold keeps it, by the same flag the retention pass uses. The rule for processed events does not change.
3. A failure of one of the two redactions does not stop the other. The log carries the organization id and the counts, the two apart.
4. The query is served by an existing index; no migration. If that turns out to be impossible, stop and raise it.
5. The operator's documentation, if it names the 24 hours, names the 14 days too.

## Definition of done

- PostgreSQL integration tests: just before and just after the limit; the error code, the key and the dead-letter count are unchanged; a legal hold keeps the payload; another organization is untouched; a replay of the emptied event is still a duplicate; a batch limit is respected and rows already emptied are not found again; the plan uses the index.
- An integration test that the media object of an emptied event is queued by the sweep of customer media, and was not before.
- Unit tests of the redactor for tasks 1 and 3.

## Constraints

- Skills: `omnichannel`, `identity-and-privacy`, `postgres-and-tenancy`, `csharp-conventions`, `testing`.

## Verification

Build and test the projects of the declared paths and `tests/architecture/Nx.Architecture.Tests`; run the integration tests against a local PostgreSQL if one can be started.

## Out of scope

- Retrying a dead-lettered event; outbound jobs; deleting the rows.
