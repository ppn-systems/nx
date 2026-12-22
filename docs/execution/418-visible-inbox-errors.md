# 418 — Errors of the inbox are seen where they happen

> **Type:** fix
> **Scope:** app
> **Depends on:** none (PRs #543 and #544 are merged)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Abstractions/IOmnichannelActions.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/**`, `ui/Nx.UI.ViewModels/Workspace/Composer/**`, `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Conversations/ConversationListViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`: only the lines that set or clear the inbox error
> - `ui/Nx.UI.Components/Views/{ConversationTimelineView,ConversationDetailsView}.axaml`
> - `ui/Nx.UI.Core/Localization/**`: only texts of this change
> - `tests/app/Nx.UI.Tests/**`: only tests of the above

## Findings

- Verified: one string, `CustomerInfoViewModel.OmnichannelErrorText`, carries every error of the inbox: a refused attachment (`MessageComposerViewModel.RefuseAttachment`), failed assignment, tag, note, quick reply, contact and conversation actions, and a failed load at start (`WorkspaceViewModel`).
- Verified: only two places show it, both inside an editor that is normally closed: the quick-reply editor (`ConversationTimelineView.axaml`) and the customer editor (`ConversationDetailsView.axaml`). Outside them, the agent's action fails and nothing is shown.
- Verified consequence: with one of these editors open, it can show an error that belongs to another action.

## Tasks

1. List every writer of the text and where its action starts. For each, the agent sees the error in the open conversation, near that action, without opening an editor.
2. An editor shows only its own errors.
3. An error goes away when the agent dismisses it, when the same action succeeds, and when another conversation opens. An error for a file of another room says so or waits for that room; it is never shown as if it belonged to the open one.
4. Remove what is then unused.

## Constraints

- One small, quiet strip above the composer is enough; no dialog and no toast. It must not cover messages, must fit the compact (mobile) layout and must not move the list while the agent reads.
- Texts say what happened and what to do, in `vi-VN` and `en-US`. No customer name, phone number, message text or file name in them.
- A screen reader is told about a new error.

## Definition of done

- [ ] For every writer, a test shows that its error is visible in the open conversation; they fail on `master`.
- [ ] Tests for task 2 and for each case of task 3.
- [ ] Headless screenshots, light and dark, wide and compact, are looked at and described in the PR; no committed image.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The state of a single failed message in the timeline, and the reason a provider refused it.
- Errors of internal chat.
