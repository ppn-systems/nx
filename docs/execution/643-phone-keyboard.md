# 643 — The phone keyboard never covers what is being typed

- **Type:** fix (client)
- **Scope:** `app/Nx.Android`, `app/Nx.Shell`, `ui/Nx.UI.Components`, `ui/Nx.UI.ViewModels`
- **Depends on:** nothing. Prompts 644 (Android AOT; owns `Nx.Android.csproj` and `.github/workflows/`) and 645 (hot paths) run at the same time.
- **Declared paths:** `app/Nx.Android/MainActivity.cs`, `app/Nx.Android/Platform/` (new), `app/Nx.iOS/` (only if the shared part needs a call), `app/Nx.Shell/Platform/`, `app/Nx.Shell/ShellApplication.cs`, `ui/Nx.UI.Components/Views/` (the root view, `Composer/`, `Timeline/TimelineHeaderView.axaml`, `ConversationTimelineView.axaml(.cs)`), `ui/Nx.UI.Components/Behaviors/`, `ui/Nx.UI.ViewModels/Workspace/Composer/`, `tests/app/`

## Findings

- The owner, on a Samsung phone with 0.0.7: while writing a message the on-screen keyboard covers the composer, so nobody sees what they type. With the keyboard closed the composer is where it belongs.
- Nothing in `app/` or `ui/` uses `IInputPane`, `IInsetsManager` or a soft input mode. `MainActivity` sets no `WindowSoftInputMode`. Avalonia 12.1.6 pads the main view for the system bars by itself (`TopLevel.AutoSafeAreaPadding`) and does nothing for the keyboard.
- Two Android worlds (`AndroidInsetsManager.cs` of Avalonia 12.1.6; target SDK here is 36):
  - Before Android 15 the window is not edge to edge. With "adjust resize" the system shrinks the window itself, yet the root insets still report the keyboard, so `IInputPane.OccludedRect` names a keyboard height once more **above** the shrunk bottom. Lifting by it would leave a gap as high as the keyboard.
  - From Android 15 edge to edge is forced, the window keeps its size, and the app has to lift its content. The bottom safe-area padding is already part of the keyboard's height there.
  - Before Android 11 the insets name a keyboard only with "adjust resize".
- The activity handles only orientation, screen size and UI mode itself. Other changes that a keyboard, a fold or split screen brings create it again.
- With the formatting bar open the composer says "Nhấn Ctrl + Shift + X để dùng định dạng văn bản" on a phone, which has no such keys (`MessageComposerViewModel.ComposerWatermark`).
- In the same screenshots: the "I" of the formatting bar is cut at its side, and in a direct chat without a subtitle the label icon under the name stands indented by the spacing of empty columns (`TimelineHeaderView.axaml`, second row).

## Decided

1. The content of the app ends where the keyboard begins, on **every** screen with a text field: composer, sign-in, server address, search, dialogs, the note and customer editors. It is solved once at the root and not per screen.
2. The lift is the **real overlap**: how far the content's bottom edge lies below the keyboard's top edge, both measured in the same coordinates. That is 0 where the system already shrank the window. The rule is a pure function with its own tests; the platform part only delivers the numbers. Android sets "adjust resize". iOS goes through the same rule.
3. The lift follows the keyboard, also when its height changes while open (suggestion row, emoji page, another keyboard, rotation, split screen), and goes away with it. No gap stays behind, also after the app was in the background with the keyboard open. A keyboard that floats covers nothing and lifts nothing.
4. Who was at the end of the conversation stays at its end when the keyboard opens and closes. Who was reading further up keeps their place.
5. Keyboard and drawers (sticker, more tools) do not stand on top of each other: opening a drawer closes the keyboard, a tap into the text closes the drawer. With the keyboard open on a short screen the text box stays visible, also with an attachment, a quote or the formatting bar above or below it.
6. On the phone layout the hint of the text box stays the usual one while the formatting bar is open.
7. The "I" is drawn in full. The label icon stands at the left edge of the name when nothing is before it.
8. The activity handles `KeyboardHidden`, `ScreenLayout` and `SmallestScreenSize` changes itself as well.

## Definition of done

- Tests of the rule: resized window, edge to edge with and without a bottom bar, floating keyboard, height change, rotation, closed.
- Headless tests through the real root view with a stand-in for the platform numbers: the composer is above the keyboard, sign-in's focused field is visible, end of conversation kept, reading place kept, drawer against keyboard, short screen.
- A desktop window is not touched by any of this.
- **Seen on Android.** Try an emulator (Android 14 and 15 or newer, x86_64; `sdkmanager` works here, there is no `/dev/kvm`, so it is slow: give it at most 60 minutes in all). Screenshots with the keyboard open go in the PR as text of what was measured, not as committed files. If it cannot run, the PR says so plainly.

## Constraints

- No reading of private Avalonia types, no fork of its insets manager. No layout loop: the lift changes nothing it is measured from.
- Vietnamese input: opening, resizing or closing must not end a composition or drop a letter.
- The heads are compiled only in CI unless the workload is installed: an unused using fails there.

## Verification

`Nx.UI.Tests`, `Nx.Architecture.Tests` and the shell's tests in full; a build of `Nx.Android` with the workload.

## Out of scope

Trimming and AOT (644), speed (645), the look of picture messages.
