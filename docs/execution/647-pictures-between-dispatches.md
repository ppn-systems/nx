# 647 — A picture that arrives between two headless dispatches never makes a pool thread the UI thread

- **Type:** test (client)
- **Scope:** the fixture `PhoneRoom` and whoever has the same fault
- **Depends on:** nothing
- **Declared paths:** `tests/app/Nx.UI.Tests/`, `app/Nx.Shell/Platform/UIDispatcher.cs`, `app/Nx.Shell/ShellApplication.cs` (only the line that makes the dispatcher), `tests/architecture/Nx.Architecture.Tests/HeadlessPlatformOwnershipStructureTests.cs`, `.agents/skills/testing/SKILL.md` (one line)

## Findings

- CI job 161703347766 (PR 841, which changes nothing in the client's views or in this test project): `PhoneMessageLayoutHeadlessTests.EveryPartOfAMessage_StaysInsideTheList("picture", 360)` failed after 23 ms in the setup of a dispatch (`HeadlessUnitTestSession.EnsureIsolatedApplication` → `DefaultRenderLoop.Add` → "The calling thread cannot access this object because a different thread owns it").
- Avalonia's headless session resets the UI dispatcher between two dispatches. The first thread that reads `Dispatcher.UIThread` in that gap becomes the UI thread, and the setup of the next dispatch throws (see the text at `HeadlessCollectionDefinition`).
- `PhoneRoom.OpenAsync` opens the workspace in one dispatch; `ConversationViewHost.RunAsync` shows it in a second one. In between, the picture of the message is read in the background and handed to `PhoneRoom.HeadlessUIDispatcher.Post`, which reads `Dispatcher.UIThread` on the pool thread (`PhoneRoom.cs:167` and `:173`). That fits the failing case, the only kind in the theory with a picture that is read at once; it was read in the code, not reproduced.
- `app/Nx.Shell/Platform/UIDispatcher.Post` reads the same static getter on the caller's thread. In the app the UI thread exists long before, so nobody is hurt there; three headless tests use this class (`ClosedDataShellTests`, `ServerKeyChangedHeadlessTests`, `UIFaultBoundaryHeadlessTests`).

## Decided

1. Prove the cause first: make the gap long in a temporary run (hold the picture until the first dispatch has ended) and see this exact exception.
2. No code of the test project reads `Dispatcher.UIThread` on a thread that is not the UI thread. A dispatcher taken once on the UI thread is only right while its dispatch lasts: a post to it after the session was reset may never run, and a picture that is never put in place is no fix. Opening and showing in one dispatch removes the gap; choose that or something as strong, and say why no post can be lost.
3. `UIDispatcher` takes the dispatcher once, where it is made on the UI thread, if that is right for every place that makes it. If it is not, leave it and say why.
4. No test is skipped, retried, slowed down or given a longer wait.

## Definition of done

- [ ] The exception is reproduced before the change and gone after it with the same hold; that forced order stays as a test, if it can be kept without a guess about time.
- [ ] Every caller of `PhoneRoom.OpenAsync` works in the new way, and the other fixtures of the project were searched for the same read; the PR names what was found.
- [ ] A guard in the architecture tests, if one can be written that is not a check of one file's text; otherwise one line in the testing skill.
- [ ] The classes that use `PhoneRoom` pass 20 times in a row; the full `Nx.UI.Tests` passes once (it needs about 12 GB: shut the build servers down first and run nothing beside it).

## Constraints

- The layout tests must check what they check today.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests`, Release, with the switches of `AGENTS.md`.

## Out of scope

Other unstable tests. The production behaviour of pictures.
