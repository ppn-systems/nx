# Prompt 626: the Windows app can be started with another way of drawing

- Type: `feat`
- Scope: `desktop`
- Depends on: none. 619, 622, 623 and 625 run in parallel and touch none of these files.

**Declared paths**

```
app/Nx.Desktop/
tests/app/                      (the existing test project that can reference Nx.Desktop, or the one that covers the shell)
docs/client-windows-drawing.md
docs/execution/626-windows-drawing-options.md
```

## Findings

1. The owner reports from one Windows machine: with the window maximized the mouse hits a place below the pointer; with a smaller window it is right. Other machines are fine. No code of this repository sizes or moves the window content, and `Nx.Desktop` sets only `OverlayPopups` in `Win32PlatformOptions`, so Avalonia 12.1.6 picks its defaults: ANGLE with `WinUIComposition`, then `DirectComposition`, then `RedirectionSurface`.
2. The cause is not known. AvaloniaUI/Avalonia issue 20252 describes a drawn UI that is shifted against its hit tests on some Windows machines; its maintainers ask to compare `RedirectionSurface`, and its author reports that software rendering avoids the fault. That issue is about other rendering modes, so it is a lead and no proof.
3. Nobody here has the machine. A release has to carry the comparison, or each guess costs a release.
4. Later facts from the owner (2026-12-25, relayed by the coordinator): the machine has Windows 10 22H2 (build 19045), and the offset appears only while the window is maximized and a sharing-blocked room is open, that is while `WindowsCaptureExclusion` has set `SetWindowDisplayAffinity(hwnd, 0x11)`. Without the sharing block it is right. So the display affinity together with the way Avalonia draws (by default ANGLE with `WinUIComposition`) is the lead. It is not proven, and nobody could reproduce it.

## Decided

Changed on 2026-12-25 after the facts of finding 4; the change is now a fix.

- On Windows 10 (build below 22000) the default is `CompositionMode` = `RedirectionSurface` only, with the default rendering modes. Windows 11 keeps Avalonia's defaults.
- Three values of one start argument, read in `Program` before the platform options are built, on Windows only:
  - `--drawing=redirection`: the default rendering modes with `CompositionMode` = `RedirectionSurface` only.
  - `--drawing=software`: `RenderingMode` = `Software` only, with `CompositionMode` = `RedirectionSurface`.
  - `--drawing=composition`: Avalonia's defaults on every Windows version, to compare.
- An unknown value, a repeated argument or another operating system starts the app as usual; it never stops a start.
- The screen capture protection does not change in any mode: same affinity value, same moments. It is never weakened to get the pointer right.
- If `RedirectionSurface` breaks a transparent or borderless window, notifications or resizing according to the Avalonia 12.1.6 source, stop and report.
- Tests: the chosen modes for build 19045, 22000 and later, each argument value over the default, and that the options reach Avalonia.
- The parsing is a small pure function apart from `Program`, with tests. `OverlayPopups` stays set in every case.
- The argument works together with `--showcase`, and a second start with the argument still only brings the running app to the front (the page says to quit it from the tray first).
- No setting in the app and no stored state.
- `docs/client-windows-drawing.md`: one short page: the known fault, the affected version, the three values, how to add one to a shortcut, to quit the app first, and what to report (Windows version, graphics card, scale, which value helps).
- Do not update Avalonia here.

## Definition of done

- [ ] Tests for: no argument, each value, unknown value, empty value, repeated argument, letter case, together with `--showcase`, and an operating system other than Windows.
- [ ] A test that the options really given to Avalonia have the chosen modes and still have `OverlayPopups`.
- [ ] `app/Nx.Desktop` builds with no warning; the PR body says whether an AOT publish was run.
- [ ] The PR body says that the fault itself was not reproduced.

## Constraints

Screen capture exclusion (sharing-blocked rooms) works on the window and must stay in every mode: say in the PR body what is known from the code, and that it was not tried on Windows. Read `csharp-conventions`, `avalonia-client` and `testing`.

## Verification

Build `app/Nx.Desktop`; run the touched test project and `Nx.Architecture.Tests`.

## Out of scope

Finding the cause, macOS, Linux and mobile, a setting in the app, an update of Avalonia.
