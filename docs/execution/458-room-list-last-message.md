# 458 — The room list carries the last message of each room

> **Type:** feat
> **Scope:** contracts, server, socket, app
> **Depends on:** PR #602 for the client's room list state. Start with contracts, server and socket; edit `RoomList.cs` only after #602 is on `master` and merged into this branch.
> **Declared paths:**
> - `contracts/Nx.Contracts.Chat/Rooms/**`, `contracts/Nx.Contracts.Common/**` only for the wire version
> - `server/Nx.Domain/Chat/**`, `server/Nx.Abstractions/Persistence/Chat/**`, `server/Nx.Application/Chat/**`
> - `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Infrastructure/Migrations/**` only if a measured plan needs an index
> - `server/Nx.Handlers/Internal/ChatWireMapper.cs`, `socket/Nx.Socket/Chat/**`
> - `app/Nx.Shell/Services/Session/**`, `app/Nx.Shell/Services/Rooms/**`, `app/Nx.Shell/Services/Conversations/**`
> - `ui/Nx.UI.Core/**`, `ui/Nx.UI.Storage/LocalStore/**`, `ui/Nx.UI.Showcase/**`, `ui/Nx.UI.ViewModels/Workspace/State/**`, `ui/Nx.UI.ViewModels/Workspace/Conversations/**`
> - `tests/**` for the projects above, with their golden files

## Findings

- `RoomSummaryWire` (reply of `SyncRooms`) has no last message and no time of activity. `WorkspaceModelMapper.MapRoomSummary` therefore sets `LastActivityAtUtc = nowUtc` and leaves the preview empty.
- After every start and every reconnect, all internal rooms look as if they were active at that moment, and a room without a newer message shows an empty preview until one arrives. The stored list on disk is overwritten with the same empty values. A member cannot see who wrote last, or when.
- `RoomTimelineSql.SyncRooms` orders by pin and `last_seq`. `last_seq` is a sequence per room (and also counts edits and reactions), so it says nothing about which of two rooms is more recent.
- The omnichannel list already carries a preview and an activity time.

## Tasks

1. `SyncRooms` returns for each room the newest message the member may see: sender, a short preview, what kind of attachment it has when the text is empty, and the time. The same visibility rules as the timeline apply: the member's cleared history and hidden messages, expired messages, a new member without access to history. A recalled message shows as recalled and carries no text.
2. The preview is cut on the server to a small constant length, never inside a character, so that a reply for a member with many rooms stays within the packet limits. State the worst case in the PR.
3. The client maps these values, orders the list by them and stores them, with the same preview text a pushed message gives (own prefix, sender name, attachment label, mention names). A room without any visible message shows no preview and sorts by a real time the server has for it, not by "now".
4. After #602: a reload keeps whichever is newer, the list's last message or the pushed one. Remove what #602 had to do only because every room of a list had the same time.

## Constraints

- One query for the list, no query per room. Check the plan with many rooms and long rooms; say what you measured, or that no PostgreSQL was available.
- `organization_id` in every table access; the tenant rules of `postgres-and-tenancy` apply.
- Unused fields that only this change makes redundant are deleted. No compatibility with older clients: raise the wire version as `wire-and-handlers` says.
- No message text in logs, push payloads or audit payloads.
- The pushed room sync (`RoomListPushService`) uses the same mapper: a push of room facts must not take back a newer preview.

## Definition of done

- [ ] Store tests: visible newest message, cleared history, hidden for me, expired, recalled, no history for a new member, attachment only, empty room, two organizations.
- [ ] A mapper test in both languages for each kind of preview, equal to what a pushed message shows.
- [ ] A client test: after a reload the order and the previews are those of the server; it fails on `master`.
- [ ] A test that a preview is cut at a character boundary (Vietnamese with combining marks, emoji).
- [ ] Golden files updated the way the skill describes.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/server/Nx.Infrastructure.Tests/Nx.Infrastructure.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The omnichannel list, the timeline, new looks of a list row.
