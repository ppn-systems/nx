# 430 — A setting that was not saved says so and shows the saved value

> **Type:** fix
> **Scope:** ui
> **Depends on:** none (PR #567 adds the notice for unanswered calls; merge it from `master` when it is there)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/**`, `ui/Nx.UI.ViewModels/Workspace/Conversations/**`, `ui/Nx.UI.ViewModels/Settings/**`
> - `ui/Nx.UI.ViewModels/Shell/ShellPreferencesApplier.cs`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs` (only wiring and the stranger preference)
> - `ui/Nx.UI.Components/Views/**` (only what shows the error or binds a switch), `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**`
> - `app/Nx.Shell/Services/Rooms/**`, `app/Nx.Shell/Services/Conversations/**`: only to answer a failed call with a status
> - `tests/app/Nx.UI.Tests/**`

## Findings

Verified by reading. How a switch looks after a failed save was only read, so confirm it in a headless view test first.

| Where | What happens when the server refuses or does not answer |
|:--|:--|
| `RoomManagementViewModel.SaveAsync` | The permission switches keep a value that was not saved; the call is discarded, and a refusal shows nothing |
| `RoomSharingBlockedViewModel.ToggleAsync` | The "block sharing" switch can show on while sharing is not blocked: a member then trusts a protection that is off |
| `RoomActionsViewModel.ToggleHideAsync`, `TogglePinAsync` | Same for hide and pin |
| `RoomNotifyLevelViewModel.ConfirmAsync`, the disappearing-messages dialog | The dialog closes before the answer; nothing is saved and nothing says so |
| `CreateGroupModalViewModel` | When the avatar step throws, the group exists but the dialog stays open, and a second try creates a second group |
| `ShellPreferencesApplier`, "messages from strangers" | The switch shows and stores a value the server did not get |
| `ConversationListViewModel.MarkAllConversationsReadAsync` | Stops at the first failure without refreshing the list |
| `ProfileModalViewModel` | The profile closes and no chat opens; a friend request that failed is shown as sent |

## Tasks

1. One way to handle a save that failed, used by all of these: the control goes back to the last saved value and a short localized text says that it was not saved, near the control or in the open dialog. A dialog closes only after the save succeeded.
2. Going back to the saved value must not send it to the server again.
3. Two quick changes of the same control: the answer to the first does not undo the second.
4. Creating a group: once the group exists, no later failure can lead to a second group. A failed avatar opens the group and says that the picture was not set.
5. "Mark all read" goes on after a failure of one room and shows what was really marked.
6. Look through the other commands in the declared view-model folders for the same pattern and fix those too, or list them under Follow-ups with file and line.

## Definition of done

- [ ] For every row a test with a refused status and one with a `TimeoutException`; each fails without the change.
- [ ] A headless view test proves that the "block sharing" switch shows off again after a failed save.
- [ ] No failure of these commands reaches the shell as an unhandled exception.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Sending messages (prompt 428), the reload after a reconnect (prompt 426), the error notice of the omnichannel panels (done in prompt 418), the server.
