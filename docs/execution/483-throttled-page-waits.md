# 483 — A throttled Messenger page waits and sends later instead of failing the reply

> **Type:** fix
> **Scope:** omnichannel
> **Depends on:** 482 (on `master`)
> **Declared paths:**
> - `satellites/Nx.Connector.Messenger/**`
> - `satellites/Nx.Satellites.Runtime/Outbound/**`
> - `server/Nx.Domain/Omnichannel/OutboundDeliveryPolicy.cs`
> - `server/Nx.Abstractions/Persistence/Omnichannel/**`, `server/Nx.Infrastructure/Persistence/Omnichannel/**` (outbound jobs only)
> - `tests/satellites/**`, `tests/server/**`

Read the `omnichannel` and `testing` skills first.

## Findings

1. **Meta's Messenger throttle is not known here.** Its rate-limit page lists error code 80006 for Messenger, 80001 for Page calls with a Page or System User token, and other 800xx codes (https://developers.facebook.com/docs/graph-api/overview/rate-limiting/). `MessengerGraphErrorMap` knows 4, 17, 32 and 613 only, so a busy page fails every reply at once with `graph_error_unknown` and the agent types it again.
2. **A known throttle is handled too impatiently.** The rest of the claimed batch is still sent, although Meta says to stop calling because further calls make the wait longer. After four attempts, about twelve minutes, the reply fails, although the limit runs over 24 hours. The answer carries `X-Business-Use-Case-Usage` with `estimated_time_to_regain_access` in minutes; nothing reads it.
3. **Definite refusals are reported as unknown.** The Messenger error page (https://developers.facebook.com/docs/messenger-platform/error-codes) lists more subcodes for "outside of allowed window" (code 10: 2534022, 2018065) and for a person who cannot be reached (10/2018108, 200/1545041). They fall to `graph_error_unknown` or `permission_denied`.

Read both pages again before you write the table: codes change, and the pages win over this text.

## Tasks

1. The error table covers the send-path codes of both pages, with the reasons that exist today where they fit. A throttle is a refusal before delivery and may be retried; a code the pages do not describe stays "unknown" and is never retried.
2. After a throttle the account sends nothing until it may again: the jobs not yet sent return to waiting without losing an attempt, and none is claimed before that time. The time comes from the header when it is there and sane, otherwise from the policy's own delays; it has an upper bound. The pause belongs to the account, survives the end of the batch, and may be lost at a restart.
3. A throttled reply is not failed after four throttles. It has its own limit in time, measured from when the agent wrote it, and then fails with `rate_limited`. Choose the limit from the messaging window and say why in the PR.
4. The shared runtime knows only "refused, try again at" and names no platform. Zalo behaves as before.

## Constraints

- No migration and no wire change. If one seems needed, open a `blocked` issue.
- At-most-once stays: a call whose outcome is not known is not repeated.
- The order rules of 482 hold during and after a pause.
- The header is outside input: parse it defensively, with source-generated JSON, and log no value but the minutes.

## Definition of done

- [ ] Table tests for every added code
- [ ] Sender or loop tests with a fake clock: a throttle in the middle of a batch stops the rest without using their attempts; nothing is called before the time; sending goes on in order afterwards; the limit of task 3; a header that is missing, broken, negative or huge
- [ ] The PR lists which new tests fail on `master`
- [ ] Every command below exits `0`

## Verification

Build and test `tests/satellites/Nx.Connector.Messenger.Tests`, the runtime and Zalo connector test projects, `tests/server/Nx.Application.Tests` and `tests/architecture/Nx.Architecture.Tests`; build both connectors; as `AGENTS.md` describes. Integration tests run in CI: read their result there before you report.

## Out of scope

- Showing the reason of a failed reply to the agent, and inbound calls to Graph.
