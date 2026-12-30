# 732 — A second start recognises an app that hangs

> **Type:** fix
> **Scope:** `shell`
> **Depends on:** none. In parallel: 731 (`app/Nx.Desktop/DrawingOptions.cs`, the drawing pages, the Windows scripts), 725 (portal), 729 (test fixtures, among them files of `tests/app/Nx.UI.Tests`).
> **Declared paths:**
> - `app/Nx.Shell/Platform/`
> - `app/Nx.Desktop/Program.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/Platform/`, and the localization tests that count or list texts
> - `docs/deploy/packages.md` (only the row on an app that does not answer)

## Context

The owner reports a Windows 10 computer whose app shows a white window that cannot be closed. Whatever makes an app hang, today it cannot be got rid of without the Task Manager: starting it again does nothing. Members do not know the Task Manager.

## Findings

Read at `e2e53cb3`:

- `SingleInstance.TryStart` returns `false` for every later start while the first process holds the lock, whether the first one answered or not, and `Program.Main` ends.
- `AnswerAsync` answers "shown" as soon as `DesktopShell` has **posted** `BringToFront` to the UI thread, not when it ran. An app whose UI thread hangs therefore answers like a healthy one.
- For the same reason a second start with `--drawing=software` never takes effect while the first hangs.
- `ForegroundHandOver` already asks Windows for the process id behind the pipe.
- At the ordinary end `DesktopShell.OnExit` waits up to two seconds for the drafts.

## Decided

1. The running app answers only when `BringToFront` really ran on the UI thread. The answer stays one byte: `1` = shown, or still starting; `2` = the UI thread did not run it within **8 seconds**.
   - While nothing is registered to show the window, the answer is `1`, as today; after 60 seconds without it, `2`.
   - An app of an earlier version always answers `1`; nothing changes against it.
   - Requests that come while one waits do not queue another `BringToFront`.
2. The limits of the pipe grow to fit: 10 seconds for one connection, 12 for the whole wait of the caller. A healthy app answers at once, so an ordinary second start is not slower.
3. When nothing answers or the connection breaks, the caller tries the lock once more: the app may just have ended. With the lock free it starts as usual.
4. On `2`, on Windows, and never for a start with `--tray`: a native message box (Yes/No, **No** is the default) says that the app does not respond, that text typed and not sent may be lost, and asks whether to end it and open it again.
5. On Yes the caller asks over the pipe once more, because the person may have waited. On `1` it ends. On `2` it takes the process id from **this** connection and goes on only when that process runs the same executable path in the same Windows session. Then it ends that process, waits up to 10 seconds for it to be gone, and calls `TryStart` once more. The new process keeps its own arguments.
6. When the process cannot be ended, does not end, or the lock is still held: one message asking to restart the computer, and the start ends. **The session vault and the local store are never opened without the lock.**
7. At most one process is ended per start, and never without a person's Yes. No restart by itself, no watchdog.
8. macOS and Linux: `2` ends the second start silently, as today.
9. The texts are Vietnamese and English in the `.resx` files. This runs before Avalonia and before the preferences are read; without a known language Vietnamese is used. No path, account or message text is shown or written anywhere.

## Constraints

- Native calls through `LibraryImport` with `DefaultDllImportSearchPaths(System32)`; Native AOT and the trimmed 32-bit edition both build without a warning.
- The message, the ending of the process and the time are passed in, so that every branch is tested without a real process or real waiting.
- Rejected: ending the process without asking (it may be a slow computer and a draft may be lost); showing the message from the running app (its UI thread is what hangs).
- Skills: `csharp-conventions`, `avalonia-client`, `testing`, `identity-and-privacy`.

## Definition of done

- [ ] Tests: a callback that never reports gives `2` and one that reports gives `1`; before registration `1`, and `2` after 60 simulated seconds; No ends without ending a process; Yes with an app that answers again ends without ending a process; another executable path is never ended; a process that does not end leads to the message and no second attempt; `--tray` never asks; an app that ends during the wait lets the second start take over; two second starts at once leave one running app.
- [ ] The existing `SingleInstanceTests` and the second-start case of `DesktopShellHeadlessTests` pass. The latter calls `TryStart` on the UI thread and runs the posted work only afterwards; it may move `TryStart` to another thread, every assertion stays.
- [ ] On Windows CI one test uses two real processes or, where that is not possible, the PR says so and which part no test runs.
- [ ] `docs/deploy/packages.md`: what a member sees when the app does not answer.
- [ ] `Nx.UI.Tests` (the touched classes) and `Nx.Architecture.Tests` are green; `CI gate` is green.

## Out of scope

Why the app hangs (731), an update of Avalonia, a watchdog, mobile.
