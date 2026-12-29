# 690 — Open a conversation the app does not hold

- **Type:** feature, wire + server + app
- **Scope:** one request that returns one visible conversation, and its use when a tapped notification or a customer row names a conversation outside the loaded page. No change to the size of the page, no paging of the inbox.
- **Depends on:** nothing open; 688 uses the result
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/`, `server/Nx.Abstractions/`, `server/Nx.Application/Omnichannel/`, `server/Nx.Infrastructure/Persistence/Omnichannel/`, `server/Nx.Handlers/`, `server/Nx.Host/Composition/`, `socket/Nx.Socket/`, `ui/Nx.UI.Core/Abstractions/`, `ui/Nx.UI.ViewModels/Workspace/`, `ui/Nx.UI.Showcase/`, `app/Nx.Shell/`, `tests/`

## Findings

- The app loads the newest 200 conversations (`OmnichannelRoomSessionService.ConversationSyncLimit`) and keeps some it held before. An older one is unknown to it: `WorkspaceViewModel.ShowRoomAsync` returns without a word when `FindRoom` finds nothing.
- A due task (679) and the list of customers in care (686) name exactly such old conversations: a customer who has been silent for months.
- `IConversationStore.GetConversationSummaryAsync` reads one summary with the member's read position, but **does not check visibility**. `CallerAccessGuard.FindVisibleAsync` does, as `ConversationSyncService.SyncConversationAsync` uses it.
- `SyncConversationsReply` carries the full conversation DTO, from which `OmnichannelModelMapper.MapConversation` builds a room.

## Decided

1. A request `GetConversation` (0x401E) with the conversation id, reply `GetConversationReply` (0x401F) with status and the same DTO as `SyncConversationsReply`. Check that both numbers are free in every class.
2. Permission `omnichannel.conversation.read`; visibility through `FindVisibleAsync`. Not visible, deleted and unknown give the same `NotFound`.
3. The Shell offers one method, "make this conversation known": held → returns it at once; otherwise asks the server, maps it, and adds it to `ChannelRoomStore` the way a pushed conversation is added. A removal push that arrives while the request runs wins. A conversation added this way survives the next list load while it is open, as `NoteOpened` does.
4. A tapped notification and the reminder of a due task use it when `FindRoom` finds nothing. `NotFound` says in one short sentence that the conversation can no longer be opened; no connection says so too. No empty conversation is ever shown.
5. The port sits on the interface that already loads conversations; 688 calls the same one.

## Definition of done

- Service and PostgreSQL tests: two organizations, an agent who may not see the conversation, a deleted one, the read position of the caller and not of another member.
- Wire, bounds, parity and socket client tests as in the skill `wire-and-handlers`.
- Shell tests: held (no request), not held, removed while the request runs, sign-out while it runs, two calls at once give one request, no connection.
- Headless test: a due reminder for a conversation outside the page opens it; one that is gone says so.

## Verification

Contracts, Socket, Application, Host, Architecture and the UI tests by filter; integration tests on a local PostgreSQL if Docker is missing, and say so.
