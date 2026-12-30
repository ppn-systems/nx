# Windows: start the app with another way of drawing

**What the app does by itself.** On Windows 10 (build below 22000) it draws in software, on the processor, and shows the window through Windows' redirection surface. On Windows 11 it uses Avalonia's defaults: graphics rendering with Windows composition.

**White window** (reported on a Windows 10 computer; the cause is not proven and the fault was not reproduced). The graphics path can stop drawing on old drivers without telling the app, which is why Windows 10 no longer uses the graphics card by default. In that state the app still runs: closing the window hides it in the tray, and quitting from the tray icon works. The Task Manager (end `Nx.exe`) is only for a window that really does not answer.

**Known fault** (seen on Windows 10 22H2, build 19045): while the window is maximized and a room that blocks screen sharing is open, the mouse hits a place below the pointer. The cause is not proven. As an attempt to fix it, on Windows 10 the app shows the window through the redirection surface. Windows 11 is unchanged. The screen sharing block is the same in every case.

A start argument chooses another way, to compare:

| Argument | What changes |
|:--|:--|
| `--drawing=software` | No graphics card: the app draws on the processor, shown through the redirection surface. The default on Windows 10. |
| `--drawing=redirection` | Graphics rendering, shown through the redirection surface. |
| `--drawing=composition` | Graphics rendering with Windows composition. The default on Windows 11. |

An unknown value, or the argument given twice, is ignored.

Drawing in software costs more the larger the screen is. A Windows 10 computer with a 4K screen may prefer `--drawing=redirection`, if the window draws correctly with it.

## How to use it

1. **Quit the app first**: right-click its icon in the tray and quit. This also works when the window is white. Only if the app really does not answer, end it in the Task Manager. A second start only brings the running app to the front and ignores the argument.
2. Copy the Nx shortcut. Open the copy's **Properties** and add the argument at the end of **Target**, after the closing quote, with a space before it: `"...\Nx.exe" --drawing=redirection`.
3. Start the app from that shortcut, open a room that blocks screen sharing, maximize the window and try again.
4. To go back, quit the app and start it from the normal shortcut.

## What to report

- Windows version (run `winver`).
- Graphics card and driver version.
- Display scale (Settings, System, Display), for each monitor.
- Which values give the fault and which do not: without argument, `software`, `redirection`, `composition`.
