# 460 — Internal messages show the sender's real name

> **Type:** fix
> **Scope:** app, ui
> **Depends on:** PR #602 and prompt 458 (PR #606) for `RoomList.cs`, `RoomPreviewText.cs` and the room summary part of `WorkspaceModelMapper.cs` only. Do everything else first; touch those only after both are on `master` and merged into this branch.
> **Declared paths:**
> - `app/Nx.Shell/Services/**`
> - `ui/Nx.UI.Core/**`, `ui/Nx.UI.Storage/LocalStore/**`, `ui/Nx.UI.ViewModels/Workspace/**`, `ui/Nx.UI.Showcase/**`
> - `ui/Nx.UI.Components/Views/**` only where a view binds a sender name
> - `tests/app/**`

## Findings

- `WorkspaceModelMapper.MapMessage` gives every internal message of another member the name `FallbackColleagueNameFormat` ("Đồng nghiệp ab12"), made from four digits of the member id. Nothing replaces it afterwards.
- So the timeline, the quote above a reply, the room list preview, the notification of a new message, search hits, the photo viewer, message details and the shared media tabs all show "Đồng nghiệp ab12" instead of the colleague's name. The placeholder is also written into the local store with each message.
- Every internal path uses that mapper: `SocketWorkspaceSession.OnTimelinePush`, `RoomSyncSessionService`, `MessageSearchSessionService`, `OverseeSessionService`.
- The Showcase seeds real names, and `ErasedAuthorLabelTests` asserts the placeholder, so no test shows the fault.
- The client can already get the names: `MemberDirectoryService.GetMemberNamesAsync` (used for omnichannel messages), the members of a room, and the contacts. `ListOrganizationMembers` lists active members only.

## Tasks

1. Everywhere an internal message is shown, its sender has the member's current display name. The placeholder stays only for a sender whose name the client cannot learn, and "erased member" for an erased one.
2. A push is shown at once: it never waits for a directory request. When the names arrive or change, rows, previews and quotes already on screen follow.
3. Messages stored earlier with the placeholder, and offline starts, show the real name as well. Decide where a name lives: the sender id is the fact, the name is looked up. Do not keep an old name in each stored message if a lookup can give it.
4. A burst of messages of unknown senders causes one directory request, and an id the directory does not know does not cause a request per message.
5. A member who left or was disabled keeps a name if the client had one. If it cannot be learnt from the server, say so in the PR as a follow-up; do not change the server here.

## Constraints

- The directory belongs to one server and one account; nothing of it survives into another account.
- No member name in logs. The notification of a new message carries what it carries today, only with the right name.
- One source of names for internal and omnichannel messages; no second cache beside `MemberDirectoryService`.
- The timeline is virtualized: no lookup that walks the whole list per row, and no full rebuild for each name.

## Definition of done

- [ ] Tests that fail on `master`: a pushed message, a synced message, a stored message with the placeholder at an offline start, a quote, a search hit, an oversee page and a new-message notification each carry the member's name.
- [ ] A test that a push is shown before the directory answers, and its row, preview and quote change when it does.
- [ ] A test for task 4, and one for an erased and one for an unknown sender.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Server, contracts, sender pictures, the admin portal.
