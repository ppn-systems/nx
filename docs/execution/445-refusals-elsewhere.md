# 445 — Contacts, message menu, merge and oversee say why nothing happened

> **Type:** fix
> **Scope:** ui
> **Depends on:** PR #585 (merged)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Contacts/**`, `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.ViewModels/Workspace/Omnichannel/**`, `ui/Nx.UI.ViewModels/Workspace/Conversations/**`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/OverseeViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/ActionNotice.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/ProfileModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Shell/ProfileModalFactory.cs`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**`
> - `ui/Nx.UI.Components/Views/**`, except the composer
> - `app/Nx.Shell/Services/**`
> - `tests/app/Nx.UI.Tests/**`

## Findings

PR #585 gave room, member and profile actions one way to say that an action was refused or got no answer (`ActionNotice`). Its body lists what it left. Read again at `bb5ffce4`:

- `ContactsViewModel`: remove a friend, answer or withdraw a request, answer a group invitation. A status that is not `Ok` is dropped, and an exception leaves the command.
- `MessageTimelineViewModel`: pin or unpin a message drops the status; "delete for me" does too and is started without anyone observing its task.
- `MessageActionsViewModel`: edit and recall show one text for every refusal, and a timeout or a rate limit leaves the command with the dialog open and no text. When the dialog now belongs to another message, `Complete` closes that one.
- `OmnichannelMergeViewModel`: a timeout leaves the dialog on the confirm step with no text. A merge whose answer is lost may have been done, so the text must not say it failed.
- `CustomerInfoViewModel.SaveCustomerInfo`: name, phone and header are changed before the call and put back only for a status. After an exception the wrong values stay. Putting them back also writes the header when another room is open by then. The tags of a customer conversation are reported by the same PR; check them.
- `OverseeViewModel`: every refusal reads "access denied", "load more" says nothing, and an exception leaves both commands.
- `ProfileModalFactory.AddFriendAsync` drops the status, so the profile dialog guesses the result from the refreshed contacts.

## Tasks

1. Each of these tells the member what happened, through `ActionNotice` or the error text the dialog already has: refused with its reason, or not known when no answer came. Nothing is shown when it worked.
2. An answer changes only the message, dialog or conversation it was asked for. One that comes after the member moved on is told in the workspace banner.
3. What was shown before the answer is put back after a failure of any kind, in the cache for that conversation and in the header only while it is open.
4. `AddFriendAsync` returns the status and the profile dialog uses it.
5. Look through the declared folders for the same pattern once more. Fix what is an action of the member. Name in the PR the loading calls you leave.

## Definition of done

- [ ] For each action a test for a refusal and one for a missing answer; for edit, recall, merge and customer info also one where the member has moved on. They fail on `master`, or the PR says which ones describe unchanged behaviour.
- [ ] New texts are in both languages. No exception text, phone number or message text is shown or logged.
- [ ] Existing tests that fix the silent behaviour are changed, not kept beside the new ones.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The composer (prompt 446 changes it at the same time), sign-in and the privacy gate (prompt 442), the server, the admin portal.
