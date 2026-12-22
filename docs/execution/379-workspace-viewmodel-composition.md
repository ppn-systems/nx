# 379 — Split WorkspaceViewModel into one ViewModel per area of the screen

> **Type:** refactor
> **Scope:** `ui`, `app/Nx.Shell`
> **Depends on:** 376 (merged)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/**`, `ui/Nx.UI.Components/**`, `ui/Nx.UI.Showcase/**`
> - `app/Nx.Shell/**`, `app/Nx.Desktop/**`, `app/Nx.Android/**`, `app/Nx.iOS/**`: only callers of moved members
> - `tests/app/Nx.UI.Tests/**`
> - `tests/architecture/Nx.Architecture.Tests/**`: only files that name a moved type, member or file

## Context

`WorkspaceViewModel` is one class in 11 partial files, about 4,370 lines. It already owns about 25 child ViewModels, but the state of the conversation list, the open room, the timeline, the composer and the customer details is still in the one class, so every change touches all of it. The owner approved the split. Users must see no difference.

## Findings

- Verified: all partial files share `_session`, `_cache`, `_prefs` and about 60 observable properties. Many `NotifyPropertyChangedFor` attributes cross areas: `IsOmnichannelRoom` alone raises ten dependants of the composer, the header and the details.
- Verified: compiled bindings are on in every UI project, so the build finds a binding to a missing member. Nothing finds a property that exists but no longer raises its change notification.
- Verified: nine `x:DataType` scopes in seven views use `WorkspaceViewModel`. Code-behind of five views, `ContentProtectionBinder`, `AppShellViewModel`, `WorkspaceScopeRegistry`, `ShellPreferencesApplier` and `ProfileModalFactory` use it too. Views compare `PropertyName` with `nameof(WorkspaceViewModel.X)`, which fails silently when `X` moves to a child.
- Verified: `IActiveRoomContext` (room id and room) already serves most child ViewModels.
- Verified: the constructor passes about 60 callbacks into children; `this.SendPlainMessageDirectAsync` alone goes to four.
- Verified: `SelectRoomCoreAsync` sets state in a fixed order: stop typing and save the old draft, header state, selection, draft, cached messages, network, details, mark read. Tests and the cache-first behaviour depend on it, and it checks after each wait that the room is still open.
- Suspected: `_suppressSelectionCallback` is set in four places and guards one property; it can stay private to the list.

## Tasks

1. Create these `sealed` ViewModels, each in its own file, exposed as one property of `WorkspaceViewModel`:
   - `Navigation`: section, compact layout, open mobile screens, details pane, bottom bar.
   - `Room`: the open room: header, kind, rights, sharing block, pinned banner, peer relationship and stranger banner, quick labels, mutual groups. It implements `IActiveRoomContext`.
   - `ConversationList`: rows, filter tabs, search, stranger row, hidden rooms, unread totals, selection, markers.
   - `Timeline`: entries, projection, media, scroll state, jump, message actions, attachment download and open.
   - `Composer`: text and IME preedit, mode, quote, attachments, pickers, suggestions, mentions, formatting, clipboard, drafts, typing, mobile panels, send.
   - `CustomerInfo`: customer edit and copy, omnichannel rights, errors, account notices.
   Move each existing child ViewModel to the area that owns it (for example the emoji picker to the composer). Adjust a border where the code shows a better one, and say so in the PR.
2. `WorkspaceViewModel` keeps only: creating the areas, session events and their disposal, initialize, resync and room selection across areas, preferences, and app-wide overlays that belong to no area.
3. Dependencies go one way: an area takes the session, the shared cache, `Navigation`, `Room` or a small interface, never `WorkspaceViewModel` and never a long list of callbacks. Where area A must react to a change in area B, use one visible subscription or one call from `WorkspaceViewModel`.
4. Change every view, code-behind file, shell type and test to the new paths. Leave no forwarding property or command on `WorkspaceViewModel`.
5. Keep every change notification. With a script, list the notification edges of `master` (attributes, `On…Changed` methods, explicit `OnPropertyChanged`) and compare them with the new code. Put the result in the PR: number of edges, and each edge that is gone with the reason. Add tests for the edges that now cross two ViewModels: a changed source raises the dependant property on its new owner.
6. Tests: move them with their subject. Delete a test that only checks structure or names.

Work in this order, one commit per area, each commit building: `Navigation`, `Room`, `CustomerInfo`, `ConversationList`, `Timeline`, `Composer`.

7. Owner addition of 2026-12-22, made while the prompt was running. As the last step, in a separate commit, divide `ui/Nx.UI.ViewModels/Workspace` into feature folders with `git mv`, namespace = folder:
   - `Workspace/`: only `WorkspaceViewModel`, the navigation area and state shared by several areas (room cache, preferences, avatar loading).
   - `Workspace/Composer`: composer, attachments, suggestions, mentions, emoji and sticker picker, poll, quick board, send contact, quick replies, drafts, and the former top-level `Composer`.
   - `Workspace/Timeline`: timeline, media loading, jump, message actions and details, share, older history, and the former top-level `Timeline`.
   - `Workspace/Conversations`: list area, rows, filters, labels, unread totals, sidebar search, new chat and new group.
   - `Workspace/Rooms`: open-room area, details drawer, members, mute, management, board, presence, in-chat search, profile.
   - `Workspace/SharedMedia`: shared media and photo viewer.
   - `Workspace/Contacts`: friends, requests, invitations, joined groups.
   - `Workspace/Omnichannel`: customer area, customer channels, assignment, merge, friend request, group participants, agent availability.

   A file that fits none goes where its only user is. No folder with one or two files and no catch-all folder. Update usings, view `xmlns` prefixes (one per namespace) and architecture-test strings. No type renames unless a name would clash. Do not edit `.agents/**` or `AGENTS.md` (prompt 383 rewrites them); list in the PR what an agent guide must know.

## Constraints

- `avalonia-client`, `csharp-aot`, `testing`, `do-not-do`. No new package, no change to a view's look, control names, texts or key handling.
- No reflection bindings and no messenger or event bus.
- Order of side effects in room selection, send, draft save and disposal stays. Posting to the dispatcher stays where it is now.
- Allocations of the hot paths (list refresh, timeline rebuild, typing) must not grow.
- `Nx.UI.ViewModels` already has namespaces `Composer` and `Timeline`; choose names that do not hide them.
- Plausible wrong results: a disabled Send button after a room switch because `IsSendBlocked` is not raised; content protection not switched off when the user leaves a protected room; a draft saved to the new room; a list row selecting its room again during a refresh; handlers left subscribed after the scope is disposed; a view that keeps the old area after the server is switched.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `WorkspaceViewModel` is one non-partial-by-topic file with only the duties of task 2.
- [ ] No area references `WorkspaceViewModel`.
- [ ] The notification comparison shows no unexplained loss, and the cross-area tests fail when their subscription is removed.
- [ ] `Workspace/` is divided into the feature folders of task 7, and the PR lists them with file counts.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r linux-x64
```

## Out of scope

- Splitting the XAML files, `AppShellViewModel`, `SettingsViewModel`, and any new behaviour.
