# 576 — A second start always reaches the running app

> **Type:** fix (desktop)
> **Scope:** how a second start asks the running app to show its window
> **Depends on:** nothing. Prompts 571 to 574 run at the same time and do not touch these files.
> **Declared paths:**
> - `app/Nx.Shell/Platform/SingleInstance.cs`
> - `tests/app/Nx.UI.Tests/Platform/SingleInstanceTests.cs`
> - `docs/execution/576-second-start-reaches-the-running-app.md`

## Findings (origin/master b7a881ab)

1. `SingleInstanceTests.ASecondStart_IsRefused_AndAsksTheFirst_UntilTheFirstEnds` fails now and then: "expected 2, actual 1" after 6 ms, in CI job 159440054182 and once in a review session. The two changes under test there have nothing to do with it.
2. Likely cause, by reading: `ListenAsync` answers one caller, disposes the pipe and opens a new one. On Unix a caller can connect to the old listening socket just before it closes. Its connection then ends without an answer, `AskToShowAsync` returns false at once although it has three seconds, and the running app never shows its window. Confirm this before you fix it.

So the member's second click on the icon does nothing when it falls into that gap. It is rare, but it is a fault of the app and not only of the test.

## Tasks

1. Reproduce it: many second starts in a row, or a listener that closes a connection without an answer. Say in the PR how often it failed before and after.
2. While its time is not up, a caller whose connection ended without an answer asks again, with a short pause so that it does not spin. An error that waiting cannot cure (no access) ends it at once. The total stays bounded by the present limit. If the cause is another one, fix that one and say so.
3. One request shows the window once: a retry happens only when no answer came.

## Definition of done

- A test that fails every time without the fix and does not depend on luck: for example a listener that drops the first connection and answers the second.
- The present test stays as strict as it is. No sleep, no wider count, no retry in the test.
- A holder that never answers still refuses after the bounded wait.
- The test class run 200 times in a row on Linux without a failure; give the numbers.

## Constraints

No new dependency and no change to the lock, the pipe name or the rule of the current user only. Windows behaviour stays the same.

## Verification

Build and test `tests/app/Nx.UI.Tests`, build `app/Nx.Desktop`, then `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

Starting with a link or a file, more than one account, the tray.
