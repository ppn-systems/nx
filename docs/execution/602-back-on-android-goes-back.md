# 602 — Back on Android goes back

> **Type:** fix (mobile app)
> **Scope:** the system Back button or gesture closes the top layer instead of leaving the app
> **Depends on:** prompt 601 (its behaviour knows which dialog is on top and how it closes). Start from `origin/master` once it is merged, or from its head when the coordinator says so.
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/`, `ui/Nx.UI.Components/Behaviors/`
> - `ui/Nx.UI.ViewModels/Shell/`, `ui/Nx.UI.ViewModels/Workspace/WorkspaceNavigationViewModel.cs`, and view models of a layer that has no way to close
> - `app/Nx.Android/` (only if the event of Avalonia does not reach the app)
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/602-back-on-android-goes-back.md`

## Findings (by reading)

1. Nothing in `ui/` or `app/` handles `TopLevel.BackRequested`, and `MainActivity` has no override. Back therefore falls through to the system from everywhere: an open chat, the details drawer, a dialog, a photo, settings.
2. The compact layout already has the states: `WorkspaceNavigationViewModel.IsMobileConversationOpen`, `IsMobileDetailsOpen`, the drawer's sub pages (`DetailsDrawer.SubPane`), the composer's drawers, in-chat search, the settings menu and its pages.

## Decided

- One handler of `TopLevel.BackRequested` in the shell view. It closes one layer per press and marks the event handled when it did.
- Order, top first: flyout or context menu, photo viewer, dialog (through the behaviour of 601), a settings page then settings, the composer's drawer or the emoji panel, selection or in-chat search, a sub page of the details drawer, the drawer, the conversation (to the list), a search or filter of the list, a tab other than the first. On the bare list Back is left to the system.
- The gates that must not be closed (privacy notice, required password, lock): Back is left to the system, never past the gate.
- Closing by Back does exactly what the on-screen button of that layer does, including saving a draft and a busy state.

## Definition of done

- Headless tests raise the event on the real shell view in the compact layout, for every layer of the list alone and for three stacked ones; the event is unhandled on the bare list and at a gate.
- A test with the wide layout: Back closes a dialog, and never the conversation.
- Say in the PR how the event reaches the app on Android (source or documentation of the Avalonia version in use), with predictive back in mind, and that it was not tried on a device.
- Each rule fails a test when taken out.

## Verification

- `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`. The Android head is compiled only in CI.

## Out of scope

- The iOS swipe gesture. Animations.
