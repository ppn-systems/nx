# 773 — The portal's tests pass on Windows too

> **Type:** test
> **Scope:** wasm tests
> **Depends on:** none
> **Declared paths:**
> - `tests/wasm/Nx.Web.Tests/**`

Read the `testing`, `admin-portal` and `csharp-conventions` skills first.

A pull request skips `Build & Test (windows-latest)` when it cannot break it, so three tests that were always red there were seen only in a full run (`ci.yml` by hand, run 52931306188). The daily run fails on them as well. The portal is right; the tests depend on the machine.

## Findings (read at `7c3ff064`)

1. `StaffReminderPortalTests.ThePage_CountsDaysFromTheServersDate_AndLeadsToTheTabThatSettlesTheItem` expects Vietnamese words without choosing a culture. The Windows runner's UI culture is English, so the page is English. `ARowOfATermThatIsOver_NamesTheFirstDayOfDeleting` in the same class sets and restores the culture and passes.
2. `TransferScriptTests.Save_GivesASafeName_ThatEndsInTheExtensionOfTheStoredType` (two cases with Vietnamese names) runs `node` and reads its output with the console's code page. `node` writes UTF-8; on Windows the text comes back as mojibake.
3. `PortraitScriptTests` and `ThemeTests` start `node` the same way and pass only because their output is ASCII.

## Tasks

1. Read the output and the error stream of every `node` process as UTF-8. If the three starts are the same code, share one helper; do not add one for its own sake.
2. Give the reminder test the culture it asserts, in the way the class already does, and restore it.
3. Look through `tests/wasm/Nx.Web.Tests` for other tests that assert Vietnamese or English words, dates or numbers without a culture of their own, and fix those that fail under another culture. Prove it by running the whole project once with `LANG=en_US.UTF-8` and once with `LANG=vi_VN.UTF-8` (or the .NET equivalent that really changes `CurrentUICulture`; show that it does).

## Constraints

- No test is skipped, deleted or loosened, and no production file changes. If a test shows a real fault of the portal, open a `blocked` issue.
- No edit of `ci.yml`.

## Definition of done

- [ ] The whole project passes under an English and under a Vietnamese culture
- [ ] `ci.yml`, started by hand on the branch, has a green `Build & Test (windows-latest)`; its run is linked in the PR
- [ ] Every command below exits `0`

## Verification

Build and test `tests/wasm/Nx.Web.Tests` and `tests/architecture/Nx.Architecture.Tests`. Then start `ci.yml` on the branch: `gh api -X POST repos/ppn-systems/nx/actions/workflows/ci.yml/dispatches -f ref=<branch>`.

## Out of scope

- Other test projects, which pass on Windows, and which jobs a pull request runs.
