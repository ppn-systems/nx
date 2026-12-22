# 381 — Divide the crowded client folders by feature

> **Type:** refactor
> **Scope:** `app/Nx.Shell`, `tests/app`
> **Depends on:** 379 (merged); 384 runs in parallel and changes line 2 of every file header
> **Declared paths:**
> - `app/Nx.Shell/**`, `tests/app/Nx.UI.Tests/**`
> - Files that name a moved namespace or path: `app/Nx.{Desktop,Android,iOS}/**`, `tests/architecture/Nx.Architecture.Tests/**`, `.github/workflows/ci.yml`, `.agents/**`, `docs/*.md`

## Context

Prompt 379 divided `ui/Nx.UI.ViewModels/Workspace` into the feature folders `Composer`, `Timeline`, `Conversations`, `Rooms`, `SharedMedia`, `Contacts` and `Omnichannel`. Two more folders hold many files without any order. The owner wants the same feature folders there, and tests in the same folders as the code they check.

## Findings

- Verified: `app/Nx.Shell/Services` has 57 files and `tests/app/Nx.UI.Tests` about 190 in its root.
- Verified: six architecture test files and `ci.yml` name paths in these folders. A scan of a folder that no longer exists can pass without checking anything.
- Verified: `SocketWorkspaceSession` is one class in 11 partial files, so they stay in one folder.

## Tasks

1. `app/Nx.Shell/Services`: divide by feature with the same folder names as `ui/Nx.UI.ViewModels/Workspace` where the feature is the same, plus the session itself, sign-in and connection, and storage.
2. `tests/app/Nx.UI.Tests`: the same folder names as the code under test, for `Nx.UI.ViewModels`, `Nx.Shell`, `Nx.UI.Storage` and `Nx.UI.Core`. Shared fakes and the headless setup get one folder.
3. Judge each test on the way. Delete a test that proves nothing: it checks names, text of a source file or a constant, or repeats another test. Do not adapt it. List each deleted test with its reason in the PR.
4. Namespace follows the folder. Update `using` lines, `xmlns` prefixes, architecture-test paths, `ci.yml` and the skills.

## Constraints

- Use `git mv` and scripts. Apart from deleted tests, only namespaces, `using` lines, `xmlns` lines and paths change. No type rename, except where a name would clash.
- A folder has at least three files. No catch-all such as `Common`, `Helpers` or `Misc`. Adjust a border where the code shows a better one, and say so in the PR.
- Plausible wrong results: a test collection definition that no longer applies; a type that a namespace such as `Composer` now hides; a guard that scans an empty folder.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] No folder of the two projects holds more than about 40 files directly; the PR lists the folders with their counts.
- [ ] The number of tests before and after differs only by the listed deletions.
- [ ] `git diff -M` shows moved files as renames.
- [ ] `python3 .agents/check_instructions.py` reports no finding.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish app/Nx.Desktop/Nx.Desktop.csproj -c Release -r linux-x64
```

## Out of scope

- Splitting classes, and the folders of other projects.
