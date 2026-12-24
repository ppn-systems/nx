# 609 — A timed mute says when it ends

> **Type:** feature (chat app)
> **Scope:** the end of a timed mute where the conversation shows that it is muted
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/`, `ui/Nx.UI.ViewModels/Workspace/Conversations/`
> - `ui/Nx.UI.Core/Services/RoomMuteState.cs`, `ui/Nx.UI.Core/Localization/`, `ui/Nx.UI.Core/Resources/`
> - `ui/Nx.UI.Components/Views/Details/`, `ui/Nx.UI.Components/Views/Workspace/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/609-a-timed-mute-says-when-it-ends.md`

## Findings (by reading)

A member mutes a conversation for 1 hour, 4 hours or until 8:00. From then on `RoomQuickActionsView.axaml` and `OmnichannelQuickActionsView.axaml` only show "Unmute". The client holds `MutedUntilUtc`, but nothing displays it, so nobody can see whether a mute ends in an hour or never.

## Decided

1. The details panel of a muted conversation says until when, in the user's time zone: the time alone when it is today, with the day when it is not, in the date format the app uses elsewhere. A mute without an end says so in words.
2. The muted icon in the conversation list has the same text as its tooltip and as its name for screen readers. If the list row has no muted icon, leave the list as it is and say so.
3. The text follows a change from another device, and goes away when the mute ends, through the timer that exists. No new timer.
4. Vietnamese and English, whole sentences with a placeholder, no pieces glued together.
5. The customer conversations use the same text (their mute is shared by the team, as today).

## Definition of done

- View-model tests with a fake clock and a fixed time zone other than UTC: today, tomorrow, without an end, expired, changed from another device, both languages.
- A headless view test for both quick-action views: the text fits the width of the panel in both languages.

## Constraints

Prompts 601, 603 and 606 are open; 607 and 608 run in parallel and add texts to the same resource files: put new entries next to related ones. Tests with a fake clock run on one thread (`SingleThreadFact`, `SingleThreadUIDispatcher`).

## Verification

`dotnet test` on `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`; `dotnet build` of `app/Nx.Desktop`.

## Out of scope

- Other lengths of a mute, and hidden conversations.
