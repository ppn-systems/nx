# Windows: start the app with another way of drawing

For support only. Use it when the mouse hits a place other than where the pointer is, or the window content is drawn shifted. The cause of that fault is not known yet; these two values let us compare.

| Argument | What changes |
|:--|:--|
| `--drawing=redirection` | The same graphics rendering, shown through Windows' redirection surface instead of composition. |
| `--drawing=software` | No graphics card: the app draws on the processor, shown through the redirection surface. |

Without an argument nothing changes. An unknown value, or the argument given twice, is ignored.

## How to use it

1. **Quit the app first**: right-click its icon in the tray and quit. A second start only brings the running app to the front and ignores the argument.
2. Copy the Nx shortcut. Open the copy's **Properties** and add the argument at the end of **Target**, after the closing quote, with a space before it: `"...\Nx.exe" --drawing=redirection`.
3. Start the app from that shortcut, maximize the window and try again.
4. To go back, quit the app and start it from the normal shortcut.

## What to report

- Windows version (run `winver`).
- Graphics card and driver version.
- Display scale (Settings, System, Display), for each monitor.
- Which value helps: `redirection`, `software`, both or neither.
