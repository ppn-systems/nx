# 731 — Windows 10 draws without the graphics card

> **Type:** fix
> **Scope:** `desktop`
> **Depends on:** none. In parallel: 732 (a second start recognises an app that hangs; `app/Nx.Desktop/Program.cs`, `app/Nx.Shell/Platform/`), 725 (portal), 729 (test fixtures and `ci.yml`).
> **Declared paths:**
> - `app/Nx.Desktop/DrawingOptions.cs`
> - `tests/app/Nx.UI.Tests/Desktop/DrawingOptionsTests.cs`
> - `scripts/publish-windows.ps1`, `scripts/windows-common.ps1`
> - `docs/client-windows-drawing.md`, `docs/deploy/packages.md`

## Context

The owner reports (2026-12-30) a Windows 10 computer on which the app shows its window with title and icon, the whole content plain white, and the window cannot be closed. All computers of the owner run Windows 10. The app has to work there without anybody typing a start argument.

## Findings

Read in this repository at `e2e53cb3` and in the source of Avalonia 12.1.6; nothing was run on Windows and **the cause on that computer is not proved**.

- `DrawingOptions.Create` sets only `CompositionMode = [RedirectionSurface]` for Windows 10. `RenderingMode` stays at Avalonia's default, ANGLE (Direct3D) first and software second.
- The choice between the two is made once, at start, by testing an off-screen context (`Win32GlManager`). A driver can pass that and fail or block at the first real window. Avalonia never changes to software afterwards.
- `WM_PAINT` ends in `MediaContext.SyncCommit(waitFullRender: true)`, a wait of the UI thread for the render thread **without a time limit** and without dispatching messages. The render thread makes the swap chain, draws and presents there. When one of these calls does not return, the window stays white and neither the close button nor the tray menu answers. It is the only mechanism found that explains both symptoms.
- When every frame fails with an error instead, Avalonia only traces it: the window stays white and closing it hides it to the tray.
- Software drawing makes no Direct3D or DXGI call: it copies the picture with `SetDIBitsToDevice`. It uses the same redirection surface and window styles, so the pointer fault of prompt 626 has no known way back.
- Measured with SkiaSharp on Linux, not in the app: a changed frame costs about 2 ms at 1920x1080, 5 ms at 2560x1440 and 28 ms at 3840x2160. An idle window costs almost nothing.
- CI passes no `--drawing` argument. When the runner's build is 22000 or later, the Windows 10 way has never been started there.

## Decided

1. On Windows 10 (build below 22000) the default is `RenderingMode = [Software]` with `CompositionMode = [RedirectionSurface]`.

| Case | RenderingMode | CompositionMode |
|:--|:--|:--|
| build below 22000, no valid argument | Software | RedirectionSurface |
| build 22000 and later, no valid argument | Avalonia's default | Avalonia's default |
| `--drawing=software` | Software | RedirectionSurface |
| `--drawing=redirection` | Avalonia's default | RedirectionSurface |
| `--drawing=composition` | Avalonia's default | Avalonia's default |
| another system | Avalonia's default | Avalonia's default |

2. An explicit `--drawing=redirection` on Windows 10 really uses the graphics card.
3. `OverlayPopups`, the handling of unknown, empty and repeated arguments and the screen capture protection stay as they are. No setting, no stored state, no watchdog that restarts the app.

## Tasks

1. `DrawingOptions` and its comment: the redirection surface because of the pointer, software because of the unbounded wait for the graphics driver.
2. The tests: the table above, also through `BuildAvaloniaApp`.
3. `publish-windows.ps1`, where it takes pictures, for each edition: start the demo also with `--drawing=software` and with `--drawing=redirection`, each with its own picture; print the runner's Windows build. The software start is required. If redirection cannot draw on a runner without a graphics card, its picture is reported and does not fail the job; say in the PR which it was. The limits of the picture check are not weakened.
4. `docs/client-windows-drawing.md`: the new defaults; that a computer with Windows 10 and a 4K screen may prefer `--drawing=redirection`; that a white or frozen window is ended in the Task Manager first, because quitting from the tray cannot work then.
5. `docs/deploy/packages.md` (Vietnamese), the row on the empty window: end the old process in the Task Manager first; from this version on the argument is needed on Windows 11 only.

## Constraints

- The PR says that the cause was not proved and the fault not reproduced. Do not call the report fixed.
- Skills: `csharp-conventions`, `avalonia-client`, `testing`, `deploy-and-ci`.

## Definition of done

- [ ] Every row of the table has a test, and reverting `DrawingOptions` makes them fail.
- [ ] CI shows a drawn picture of the app with `--drawing=software` for x64 and x86.
- [ ] Both pages say what the code does.
- [ ] `Nx.UI.Tests` (class `DrawingOptionsTests`) and `Nx.Architecture.Tests` are green; `CI gate` is green.

## Out of scope

Proving the cause, an update of Avalonia, a setting in the app, the single-instance handling (732).
