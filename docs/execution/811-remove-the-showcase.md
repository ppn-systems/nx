# 811 — Remove the Showcase: the demo mode, its project and its tests

**Skills:** `avalonia-client`, `testing`, `csharp-conventions`, `deploy-and-ci` (the Windows script), `agent-instructions` (task 6).
**Depends on:** nothing open. Prompt 802 runs at the same time in `wasm/`, `tests/wasm`, `DeadMemberAllowList.cs` (other lines), `docs/pdp-compliance.md` and two other skills: stay out of those.

## Why

The owner decided on 2026-12-31: the Showcase goes, with everything that belongs to it. It is about 5,700 lines of invented data and a second, simulated implementation of the whole workspace that every new feature of the app must feed, and it ships inside the desktop app. No customer uses it.

## Findings

Read at `7d5d3f06`; check against master.

- Product: `ui/Nx.UI.Showcase` (31 source files); `app/Nx.Shell/Platform/ShowcaseHost.cs`; `--showcase` in `app/Nx.Desktop/Program.cs`; the demo branches in `ShellApplication.cs:95-145` and `SingleInstance.TryStart(isShowcase)`; `showcaseSessionFactory`, `OpenShowcaseAsync` in `AppShellViewModel`; `onShowcaseRequested`, `IsShowcaseAvailable`, `EnterShowcaseCommand` in `ChooseServerViewModel`; the button in `ChooseServerView.axaml:475-490`; `ShowcaseButtonLabel` in both resx files and `LocalizationService.Strings.cs`.
- Project lists: `Nx.sln`, `app/Nx.Desktop.slnx`, `ui/Nx.UI.slnx`, `tests/Nx.Tests.slnx`, the references of `Nx.Desktop`, `Nx.UI.Tests`, `Nx.Architecture.Tests`.
- Guards: `LayerDependencyTests` (two rows and `ShowcaseNamespace_IsNamedOnlyByDesktopEntryPoint`), `ClientChannelKindGuardTests.cs:23`, four entries in `DeadMemberAllowList.cs`.
- **The tests of the app stand on it.** 226 files of `tests/app/Nx.UI.Tests` name it: 85 use `ShowcaseShellFactory`, 78 `ShowcaseWorkspaceSession`, about 200 the small doubles in `Fakes/` (`SynchronousUIDispatcher`, `InMemoryFilePickerService` and others). Nearly all of them test the app (sending, receipts, focus, layout, leaks), not the demo.
- `scripts/publish-windows.ps1:40-53` starts the published program with `--showcase` to see that it draws the main screen, also with `--drawing=software` and `--drawing=redirection`.
- "offline showcase" stands in doc comments of `ui/Nx.UI.Core` and `ui/Nx.UI.Storage` as the reason why something may be null.

## Decided

1. The word Showcase and the demo mode leave the repository: product, tests, scripts, documents, skills. Only earlier prompts in `docs/execution/` keep it.
2. An unknown argument `--showcase` does nothing: the app starts as usual.
3. Tests that test only the demo are deleted: `ShowcaseInboxTests`, `PhoneDuplicateShowcaseTests` (check first that the merge of two customers with one number is covered against the view models elsewhere; if not, keep that case without the demo), the three showcase tests of `ShellStartupTests`, the demo case at the end of `SingleInstanceTests`, `ShowcaseNamespace_IsNamedOnlyByDesktopEntryPoint`, and any other whose subject is the demo's own data. List each in the PR with the reason.
4. **Tests of the app stay**, with the same assertions. What they need moves into `tests/app/Nx.UI.Tests/Fixtures/` as test doubles named for what they are: `FakeWorkspaceSession`, `FakeWorkspaceShell` (the factory), `FakeWorkspaceData`, the small doubles with the prefix `Fake`. `git mv` first, so that history follows.
5. Then the double is cut down to what the tests read: seeds, sample pictures, simulated answers and delays, and implemented members that no test reaches go; an interface member that must exist but nobody calls throws `NotSupportedException`. Members that are null by contract ("not supported") are null. State the lines before and after.
6. The branches of the product that existed only for the demo go too. Look at each "null means unsupported (offline showcase)": where only the demo returned null, make the member not nullable and remove the branch that hides the feature, when that touches at most the callers; where a real case also gives null, name the real case in the comment. `NullStartupRegistrationService` and `OmnichannelPermissionSet.All` go or move to the tests if nothing in the product uses them.
7. `publish-windows.ps1`: the software and redirection starts take the first screen. Keep a check on that screen that is as strict as today's (not blank, right size). Say in the PR what is no longer seen: the main screen of the published Windows program. Do not add a hidden switch to replace it. Look whether the sign-in run of the Android emulator covers the main screen, and say so.
8. D11 in `AGENTS.md` loses the half sentence about `ui/Nx.UI.Showcase` (approved by the owner here).

## Tasks

1. Move and rename the doubles, tests green. Commit.
2. Remove the demo from the product and the script. Commit.
3. Cut the doubles down, delete the tests of decided 3. Commit.
4. Decided 6. Commit.
5. Solutions, project files, guards, `scripts/test-seconds.json` (entries of renamed or deleted classes; keep the mark `serial`).
6. `AGENTS.md` D11, `avalonia-client` (four places; say how one looks at a change now: pictures by the headless tests), `prompt-author`, `wire-and-handlers`, `check_instructions.py`, `CONTRIBUTING.md`; then run `python3 .agents/check_instructions.py`.

## Declared paths

`ui/**`, `app/Nx.Desktop/**`, `app/Nx.Shell/**`, `app/*.slnx`, `Nx.sln`, `tests/app/**`, `tests/Nx.Tests.slnx`, `tests/architecture/**`, `scripts/publish-windows.ps1`, `scripts/windows-common.ps1`, `scripts/test-seconds.json`, `AGENTS.md`, `CONTRIBUTING.md`, `.agents/**` (only the places named). No server file, no packet, nothing in `wasm/`, no package.

## Constraints

- No visible change in the app apart from the demo button, which no member saw.
- Tests on isolation, privacy, key pinning, local data and fixed bugs are not deleted. If one can only live on data of the demo, that data stays in the double.
- Do not move other files into new folders; a prompt for that follows.

## Definition of done

- [ ] `git grep -i showcase` finds only `docs/execution/`
- [ ] `ui/Nx.UI.Showcase` is gone, and the desktop app is published without it (size of the program before and after in the PR, if the session can publish)
- [ ] The number of tests before and after, and every deleted test with its reason
- [ ] Each kept test asserts what it asserted before; none is skipped or loosened
- [ ] All parts of `Nx.UI.Tests` and the architecture tests pass; a full run of `ci.yml` on the branch is green, the Windows installer job included
