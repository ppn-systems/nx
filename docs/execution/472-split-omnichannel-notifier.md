# 472 — The omnichannel notifier is split by subject

> **Type:** refactor
> **Scope:** server
> **Depends on:** nothing
> **Declared paths:**
> - `server/Nx.Abstractions/Omnichannel/**`
> - `server/Nx.Handlers/Realtime/**`
> - `server/Nx.Application/Omnichannel/**`, `server/Nx.Host/Composition/**`, `server/Nx.Host/Omnichannel/**`, `server/Nx.Host/Startup.cs` only where the interface is used
> - `tests/server/**` only where the interface or its double is used

## Findings

Read on `master` at 8580f96f.

- `IOmnichannelRealtimeNotifier` has 13 methods on five subjects. Its implementation `server/Nx.Handlers/Realtime/OmnichannelRealtimeNotifier.cs` has 517 lines.
- Each consumer needs one or two of them:

| Subject | Methods | Used by |
|:--|:--|:--|
| Conversations and messages | channel message, conversation changed, message and conversation, marker changed, conversation tags changed | `ConversationEventPublisher`, `ConversationSummaryPublishing`, `ConversationMarkerService`, `InboundMessageFanOut`, `TagService`, `OmnichannelEventRelay` |
| Contacts | channel contact changed | `InboundMessageFanOut`, `InboxService` |
| Catalogs | tags changed, quick replies changed | `TagService`, `QuickReplyService` |
| Routing | routing settings changed, agent availability changed | `RoutingEventPublisher` |
| Channel accounts | account status, QR login, history fetch finished | `OmnichannelEventRelay` |

- So every test double carries all 13 methods, and `RealtimePublisher` forwards all of them.

## Tasks

1. Replace the interface with one per subject, and the class with one per subject. The table is a proposal: change the cut if the code shows a better one, and say why.
2. Each consumer takes only the interfaces it calls. No interface that inherits all of them, and no facade that forwards to them; the old interface and class are deleted.
3. The sending steps the methods repeat (rent a packet, send to a group, to a member's connections or to an audience, log a failure) are written once where they are really the same.
4. `RealtimePublisher` no longer carries what it only passed on for this interface. Tests that only checked that forwarding are deleted.

## Constraints

- No behaviour change: who receives what, the redacted and the full account status, the order message then conversation, one audience lookup for both, failure logging, cancellation.
- Packets are returned to the pool on every path, as now.
- No wire, SQL or permission change.
- A fault you find goes into the PR as a follow-up, not into the diff.

## Definition of done

- [ ] `IOmnichannelRealtimeNotifier` and `OmnichannelRealtimeNotifier` are gone; no consumer takes an interface it does not call
- [ ] Existing assertions on what is sent, and to whom, are unchanged
- [ ] A test covers that a connection without manager access gets only the redacted account status (name the existing one if there is one)
- [ ] `Nx.Host` builds without a warning; every command below exits `0`

## Verification

Build and test `tests/server/Nx.Application.Tests`, `tests/server/Nx.Host.Tests` and `tests/architecture/Nx.Architecture.Tests` as `AGENTS.md` describes, and build `server/Nx.Host/Nx.Host.csproj`. Integration tests need PostgreSQL: use a local server where the fixtures allow it, and name what only CI runs.

## Out of scope

- The chat notifier, `ConversationAudienceFanOut` and the group names.
