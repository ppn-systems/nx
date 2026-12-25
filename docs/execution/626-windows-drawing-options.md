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

## Decided

- Two start arguments, read in `Program` before the platform options are built, on Windows only:
  - `--drawing=redirection`: the default rendering modes with `CompositionMode` = `RedirectionSurface` only.
  - `--drawing=software`: `RenderingMode` = `Software` only, with `CompositionMode` = `RedirectionSurface`.
- Without the argument nothing changes. An unknown value, a repeated argument or another operating system starts the app as usual; it never stops a start.
- The parsing is a small pure function apart from `Program`, with tests. `OverlayPopups` stays set in every case.
- The argument works together with `--showcase`, and a second start with the argument still only brings the running app to the front (the page says to quit it from the tray first).
- No setting in the app, no stored state, no automatic detection: this is for support until the cause is known.
- `docs/client-windows-drawing.md`: one short page: what the arguments do, how to add one to a shortcut, to quit the app first, and what to report (Windows version, graphics card, scale, which value helps).
- Do not change the default and do not update Avalonia here.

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
