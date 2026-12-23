# 537 — Delete customer media that no message or contact holds

> **Type:** fix
> **Scope:** storage
> **Depends on:** 534 (the sweep of unsent chat files)
> **Declared paths:**
> - `docs/execution/537-unheld-customer-media.md`
> - `server/Nx.Application/Retention/**`, `server/Nx.Abstractions/Persistence/Retention/**`, `server/Nx.Infrastructure/Persistence/Retention/**`
> - `server/Nx.Infrastructure/Migrations/Scripts/0046_unheld_customer_media.sql`
> - `tests/server/**`

## Findings

1. A connector copies a customer's photo, video or file to our bucket and records a committed `OmniMedia` object (`MediaRehoster`) before anybody knows whether a message will hold it. `ZaloInboundMapper` does this before `TryEnqueueInboundEventAsync`, so an event that was received already leaves a second copy behind.
2. More copies without a holder: the echo of a file sent from Nx (the event is new, the message is already stored), an event that is dropped, further attachments of an event of which only one is used, an avatar that could not be set, and a record written while the connector was stopping (`MediaFileUnsettled`).
3. Nothing cleans these up. They are personal data of customers, count towards the organization's storage limit, and the erasure of a customer does not find them because no row names them.
4. An object can wait for its message inside `omni_inbound_event.payload` (`attachments[*].objectId`) for as long as the event is neither processed nor redacted. A dead-lettered event keeps its payload too.
5. 534 added the sweep of `ChatAttachment` objects: two statements in one transaction, a window with two named bounds, batches, legal hold. Two older statements already say what holds an `OmniMedia` object: `DataSubjectSql.QueueUnreferencedOmniMedia`, for messages and contacts.

## Tasks

1. **Sweep.** One more step beside the one of 534 queues committed `OmniMedia` objects inside the same kind of window (24 hours to 30 days after `committed_at`, own named constants) that are held by no `omni_message`, by no `omni_contact.avatar_object_id`, and named by no attachment of an inbound event that is not processed yet, dead-lettered ones included.
   - The event test reads the unprocessed events of the organization once, not once per object, and uses an index. It must be safe for a payload that is not of the expected shape: such an event may not stop the sweep, and an id in it that can be read still holds the object.
   - Write the event test as an anti-join, not as `NOT IN (SELECT …)`: that form stops being hashed when the planner's estimate exceeds `work_mem` (review of 534: 78 s with 40,000 rows).
   - Organization legal hold as in 534. An `OmniMedia` object has no room.
   - Share the shape of the statements and of the store method with 534; do not copy a third variant if the two can be one.
2. **Same form in the older sweep.** `RetentionSql.UnusedProfilePicture` uses `NOT IN` over the pictures in use and slows down the same way in a very large organization. Write it as an anti-join too, without a change of what it selects, and show both plans.
3. **Migration `0046`:** a partial index for the sweep, if the plan needs it. Update the tests pinned to the migration set.

## Definition of done

- PostgreSQL tests: a copy without a holder is queued after 24 hours, not before, and not when older than the window; held by a message, by a contact picture, by a waiting event, by a dead-lettered event: never queued; a processed event no longer holds it; the copy of a duplicate event and that of an echo go while the first one stays; legal hold; a second organization is untouched; held objects beyond one batch do not hide an unheld one; a malformed payload.
- A race test: the event is applied and marked processed while the sweep runs, in both orders. State in the PR why the order "message committed, then event processed" makes the second statement of the sweep safe, and that no writer stores an `OmniMedia` id older than 24 hours without a lock or an unprocessed event. If one does (an outbound message that sends customer media again, a contact merge, an avatar), test it.
- `EXPLAIN (ANALYZE, BUFFERS)` in the PR with 300,000 `omni_message` rows, 100,000 `OmniMedia` objects in total, 20,000 inside the window, and once with 5,000 and once with 50,000 unprocessed events, at the default `work_mem`.

## Constraints

- Skills: `postgres-and-tenancy`, `omnichannel`, `identity-and-privacy`, `testing`.
- The sweep locks only storage rows, with `SKIP LOCKED`. No log with a file name, a customer or an id: counts only.

## Verification

Build every project you changed; build and test `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Architecture.Tests`. Run the PostgreSQL tests against a local PostgreSQL if you can; otherwise say that they ran only in CI.

## Out of scope

- Downloading less in the first place (a duplicate check before the download in the Zalo connector).
- How long a dead-lettered event keeps its payload.
- Any change under `satellites/`, `app/`, `ui/`, `wasm/`, `socket/` or `contracts/`.
