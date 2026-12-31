# 760 — "Thêm thành viên" is shown only to who may add, and unit groups say where members come from

> **Type:** fix
> **Scope:** `ui`
> **Depends on:** none. 759 (menus) and 750 (timeline) run beside this one
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/`, `ui/Nx.UI.ViewModels/Workspace/Details/`, `ui/Nx.UI.ViewModels/Workspace/Timeline/` (welcome card only)
> - `ui/Nx.UI.Components/Views/Details/`, `Views/Timeline/TimelineHeaderView.axaml` and the welcome card's view, `Views/EditRoomProfileModalView.axaml`
> - `ui/Nx.UI.Core/` (strings; the caller's rights if the client does not expose them yet), `ui/Nx.UI.Showcase/`
> - `tests/app/`, `tests/ui/`

## Context

The owner asked on 2026-12-31: hide "Thêm thành viên" and stop `AddMembersModal.OpenCommand` when `room.ManagedUnitKind != OrganizationUnitKind.None`, and also when the room is closed, in oversee mode, or the caller may not add members; say in the group's details that the members are managed in the admin portal (as `Rooms_ManagedNotice` does there); and lock the name in the edit dialog of such a room.

A group with a unit kind is made and filled from a unit (class, campus, team) in the portal.

## Findings (master f7481de1)

- `ActiveRoomViewModel.cs:78`: the add dialog opens for every group or channel. Four entries lead to it: `Details/RoomQuickActionsView.axaml:152`, `Details/MembersPaneView.axaml:9` (always shown), `Timeline/TimelineHeaderView.axaml:269`, and the invite link of the welcome card (`MessageTimelineViewModel.cs:527`, `TimelineEntryProjector.cs:363`).
- The server already refuses, and its rules are right. Do not change it. `server/Nx.Domain/Chat/RoomAuthorizer.cs`:
  - `CanAddMembers`: never for a direct or managed room; otherwise a room owner or moderator **with** the permission `ChatRoomManageMembers`, or an organization admin/owner on a **public** channel. `ResolveAddMembersAccess`: never when closed. Note that a plain room owner without the permission is refused, and an organization admin on a public channel is allowed without a room role.
  - `CanRemoveMember`, `CanSetMemberRole`: never for a managed room.
- `RoomModerationService.UpdateRoomProfileAsync`: in a managed room another name is `Forbidden`; topic and picture stay editable.
- `RoomActionsViewModel.cs:248` already hides leaving and dissolving for a managed room.
- `ShowRights` runs on opening and on every change of the room.

## Tasks

1. One property on the active room, `CanAddMembers`, that mirrors `CanAddMembers` plus closed and oversee, computed where the other rights are (`ShowRights`) and raised when the room, the caller's role or the caller's permissions change. Use it for all four entries **and** as `canOpen` of the dialog. If the dialog is open and the right goes away, close it.
2. If the client does not know the caller's permission `ChatRoomManageMembers`, look for how it knows other permissions (for example of the inbox) and use that; do not guess from the role. If the server does not send it at all, open a `blocked` issue instead of changing the wire.
3. The welcome card shows no invite link when the right is missing, and its reuse check (`TimelineEntryProjector.Welcome`) must notice a change of the right.
4. Members pane and details of a managed room: a short notice in place of the button. Vietnamese: "Đây là nhóm tự động theo đơn vị. Thành viên được quản lý ở trang Quản trị." English: "This group follows an organization unit. Its members are managed in the admin portal." Shown to every member of such a group; no button and no notice in a group where the caller merely lacks the right.
5. The actions on a member (remove, change role) are not offered in a managed room. Check how the rows get their rights and mirror `CanRemoveMember` and `CanSetMemberRole` for managed rooms only.
6. `EditRoomProfileModal` of a managed room: the name is read-only and looks it, with one line below: "Tên nhóm theo tên đơn vị, đổi ở trang Quản trị." / "The group takes its name from the unit; change it in the admin portal." Topic and picture stay editable, and saving them must work: the name sent has to be exactly the current one, also when it was changed in the portal while the dialog was open. Check every other place where a group is renamed (pencil in the header).
7. Phone and desktop alike. Accessible names stay; a read-only name is announced as such.

## Definition of done

- Tests per case for the shown entries **and** the command: managed; closed; oversee; member; owner or moderator with and without the permission; organization admin in a public and in a private channel; normal owner still can. The command refuses even when called directly.
- Tests: right lost while the dialog is open; welcome card after a change; managed room saves a topic with the name unchanged and with the name changed meanwhile.
- Pictures of details, members pane and edit dialog of a managed room, phone and desktop, light and dark, in the PR.
- UI tests and `tests/architecture/Nx.Architecture.Tests` pass. A draft pull request with green `CI gate`.
