# 651 — Fewer round trips for customer messages

- **Type:** perf (server)
- **Scope:** visibility, inbound apply and the conversation projection of the inbox
- **Depends on:** nothing. Prompt 650 rewrites the inside of `OrganizationDbSession` at the same time; do not edit that class.
- **Declared paths:** `server/Nx.Infrastructure/Omnichannel/`, `server/Nx.Application/Omnichannel/`, `server/Nx.Application/Abstractions/`, `server/Nx.Handlers/Realtime/`, `tests/server/`, `tests/satellites/`

## Findings

- `AudienceResolver` and `CallerAccessGuard` read the conversation, then the routing settings of its account, in two sessions. `OmnichannelEventRelay.RelayDeliveryAsync` opens three per notification.
- `PostgresInboundMessageStore.TryApplyAsync` sends identity profile, customer name and detected phone as three trips while it holds the conversation lock, for every inbound message.
- The column list and joins of a conversation summary are written in `ConversationSql` and again in `InboxQuerySql`, read by one mapper by position.
- `ChatRealtimeNotifier` repeats the send loop of `OmnichannelSender.ToMemberAsync` in four places.

## Decided

1. One store method joins conversation and settings and returns what visibility needs.
2. Profile, name and phone go in one batch, and the pin travels with the first command. The locks keep their order: contact, then conversation.
3. One text fragment holds the summary projection.
4. One neutral sender serves both notifiers.

## Definition of done

- A table in the PR: round trips before and after for an inbound message, a delivery change and a request of an agent without the assign permission; tests pin the new counts.
- Tests: a conversation without a settings row keeps today's default; an agent who may not see a conversation is still refused on each changed path; another organization still sees nothing.
- A changed name alone, a changed phone alone and nothing changed still report a contact change as today.

## Constraints

- Remove code rather than add layers. No compatibility path for an earlier build. A test that only pinned what you replace goes; name it in the PR.
- The findings come from reading code, not from measuring. Check each one first; where it proves wrong or worth nothing, leave the code and say so in the PR.
- D15 and D16: what is sent to customers does not change. No migration.
- Phone numbers stay out of logs.

## Verification

`Nx.Application.Tests`, `Nx.Host.Tests`, the satellite tests and `Nx.Architecture.Tests`, the integration tests against a PostgreSQL of your own (`NX_TEST_POSTGRES_ADMIN_CONNECTION`).

## Out of scope

Chat stores and the tenant session (650), indexes, connectors.
