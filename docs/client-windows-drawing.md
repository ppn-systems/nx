# Windows: start the app with another way of drawing

**Known fault** (seen on Windows 10 22H2, build 19045): while the window is maximized and a room that blocks screen sharing is open, the mouse hits a place below the pointer. The cause is not proven. As an attempt to fix it, on Windows 10 (build below 22000) the app now shows the window through Windows' redirection surface. Windows 11 is unchanged. The screen sharing block is the same in every case.

A start argument chooses another way, to compare:

| Argument | What changes |
|:--|:--|
| `--drawing=redirection` | Graphics rendering, shown through the redirection surface. The default on Windows 10. |
| `--drawing=composition` | Graphics rendering with Windows composition. The default on Windows 11, and the way earlier releases drew on Windows 10. |
| `--drawing=software` | No graphics card: the app draws on the processor, shown through the redirection surface. |

An unknown value, or the argument given twice, is ignored.

## How to use it

1. **Quit the app first**: right-click its icon in the tray and quit. A second start only brings the running app to the front and ignores the argument.
2. Copy the Nx shortcut. Open the copy's **Properties** and add the argument at the end of **Target**, after the closing quote, with a space before it: `"...\Nx.exe" --drawing=redirection`.
3. Start the app from that shortcut, open a room that blocks screen sharing, maximize the window and try again.
4. To go back, quit the app and start it from the normal shortcut.

## What to report

- Windows version (run `winver`).
- Graphics card and driver version.
- Display scale (Settings, System, Display), for each monitor.
- Which values give the fault and which do not: without argument, `redirection`, `composition`, `software`.
