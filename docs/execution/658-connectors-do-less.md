# 658 — Connectors do less for each pass and share their plumbing

- **Type:** perf, refactor (satellites)
- **Scope:** `satellites/` and the two delivery stores they use
- **Depends on:** nothing. Prompts 650 and 651 change the chat and inbox stores at the same time; of `server/` touch only the two stores named here. Prompt 659 changes how Messenger learns about media.
- **Declared paths:** `satellites/`, `server/Nx.Infrastructure/Omnichannel/PostgresOutboundJobStore.cs`, `server/Nx.Infrastructure/Push/`, `tests/satellites/`, `tests/server/Nx.Application.Tests/`, `tests/architecture/`

## Findings

- Every outbound pass opens one transaction to take back abandoned jobs and one to claim, neither with the deferred pin: about seven round trips, per message of an agent and every 30 s per idle account. `Nx.FCM` does the same every 15 s per organization.
- `S3MediaBlobStore.GetAsync` lets network failures out that `PutAsync` and `DeleteAsync` wrap, so an outage of the bucket reads as an internal error in the Messenger sender; the Zalo sender catches another set for the same call.
- `ErrorDescription` and the configuration exception are the same file in both connectors. All three `Program.cs` repeat the refusal of a privileged role and the stop signals. The gate that keeps two sweeps apart exists only in the Zalo supervisor, although `ConnectorRunLoop` can run two at once for every platform.
- Downloads grow a `MemoryStream` and copy it, also when the length is known. Messenger has 256 MB and no shared limit for what it sends and receives.

## Decided

1. Taking back and claiming share one deferred session, in this order.
2. `GetAsync` wraps like its siblings, and both senders use one filter.
3. What both connectors repeat has one home, inside the layers the architecture tests allow; the sweep gate belongs to the run loop.
4. A known length is read into a buffer of that size, still within the cap; one gate bounds media in Messenger's memory.

## Definition of done

- Round trips per idle pass and per sent message before and after in the PR, pinned by tests.
- Tests: a job taken back is claimed in the same pass; two workers never claim one job; a crash between claim and send still leaves the job unknown rather than sent twice; two sweeps never overlap, on either platform; a server that lies about the length is cut off at the cap or refused.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- A customer never gets a message twice. If joining the two steps weakens that in any case, leave them apart.
- D15, D16: no platform name outside the capability table, no new Zalo call. `Nx.FCM` stays without a listener.

## Verification

All of `tests/satellites`, the outbound and push store integration tests against a PostgreSQL of your own, `Nx.Architecture.Tests`.

## Out of scope

Migrations (659), compose memory limits, new platforms.
