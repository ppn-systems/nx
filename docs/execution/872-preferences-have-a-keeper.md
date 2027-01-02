# 872 — A preference can no longer be reset by a screen that forgot it

> **Type:** fix
> **Scope:** `client`
> **Depends on:** nothing. 861, 868, 869, 870 and 871 run at the same time in other parts of the app.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Settings/**`, `ui/Nx.UI.ViewModels/Shell/**` or where `AppShellViewModel` lives, and the files that read or write a preference through `SettingsViewModel`
> - `ui/Nx.UI.Core/**`: `UserPreferences` and its store
> - `app/Nx.Shell/**`, `app/Nx.Desktop/**`, `app/Nx.Android/**`, `app/Nx.iOS/**`: only the lines that build or read it
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The whole set of preferences is written back from the properties of one screen. A new preference that is missing in one long method is lost at the next save, and nothing says so.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Keep preferences in a PreferencesKeeper, not in the Settings screen's view model (CU6)

**What is wrong.** ui/Nx.UI.ViewModels/Settings/SettingsViewModel.cs writes the whole snapshot from its own properties (ToPreferences 767-809) and reads it back in ApplySnapshot 821-873. A new preference also needs UserPreferences, a property and OnXChanged (930-975); one forgotten in ToPreferences is silently reset on the next save. It also keeps values no settings page shows: four dictionaries of per-account customer view choices (631-708), last sign-in (734), last shown account (605-732), keeps-running hint (711). Customer choices travel CustomerListViewModel, WorkspaceFactory, AppShellViewModel:236, Settings and back; commits 3f39abacc, 515ce598e and ebde0f2c9 each extended that chain.

**Checked by a second reader.** True: after loading, Save ignores its change and writes ToPreferences(), so a property forgotten there is reset. The cure can be much smaller, because every handler already passes a Func<UserPreferences, UserPreferences>. Note one trap: three shortcut keys are trimmed and upper-cased only in ToPreferences.

**Do.** Step 1 (S): a PreferencesKeeper in Nx.UI.ViewModels/Settings holds Current, applies Update(change) to it, saves it, and replays changes made before the load. SettingsViewModel.Save calls Update(change); ToPreferences returns Current; the trimming of the three keys moves into their handlers. Step 2: customer view choices, last sign-in, last shown account and the keeps-running hint move to the keeper, and the four dictionaries become one Dictionary<string, CustomerViewChoice>. The tests of AppShell that read ToPreferences() stay valid.

**Mind.** Changes made before the file has loaded must still win. The four-dictionary file shape changes (acceptable before production). SettingsViewModel is named in 29 files, mostly tests; the file count is for production code and estimated.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Two commits, one for each step. A file written by the version before is read: theme, language, notifications, shortcuts, last sign-in and server stay as they were; the saved choices of the customer views may start anew.
- A value that decides on privacy (lock of the app, text in notifications) never falls back to the open side when the file is damaged or a field is missing.
- No preference is written more often than today, and not at all while the app starts.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test goes over every property of `UserPreferences` by a list that fails when one is missing, changes another one and finds all of them kept
- [ ] A test changes a preference before the file is loaded, and the change wins
- [ ] A test reads a file in the form of today
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
