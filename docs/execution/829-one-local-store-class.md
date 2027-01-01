# 829 — One class for the local store, on disk and in memory

> **Type:** refactor
> **Scope:** `ui/storage`, `app/shell`
> **Depends on:** 828 merged
> **Declared paths:**
> - `ui/Nx.UI.Storage/LocalStore/`
> - `app/Nx.Shell/Services/Connection/`, `app/Nx.Shell/Services/Session/`
> - `tests/app/Nx.UI.Tests/`, `tests/architecture/Nx.Architecture.Tests/`
> - `scripts/test-seconds.json`

## Context

`ILocalWorkspaceStore` is written twice: once on the database and once by hand in `InMemoryLocalWorkspaceStore`. Each rule about messages has to be made in both, and tests exist only to keep the two equal. Since 828 the engine can work without a disk (`UseVolatileMemory`), so the second is no longer needed.

## Findings

Verified at `f3e202738`, before 828:

- `InMemoryLocalWorkspaceStore` is used when the store cannot be opened (`ServerConnectionGateway`), by `CustomerStoreGate` before the data is open and as its stand-in, and by many tests.
- Its tasks are complete when they are returned. Tests and some callers depend on that. The store on disk answers through a queue.
- It keeps the objects it was given. A store that writes JSON gives back a room without what has `[JsonIgnore]`: tags, deal step, due time and, since 828, the phone number. `MergedCustomerAndRemovedTagTests.MergeFirstSeenByTheListAfterAStart_TakesTheStoredPhoneOffThePanel` puts a phone number into it and expects it back.
- `LocalStoreDuplicateIdParityTests` and others run the same case against both.

Suspected: a store that is made for each account before its data is open may cost start time or memory that the hand-written one does not. Look at where `CustomerStoreGate` creates it, and create it only when it is first used if so.

## Decided

1. The store class of 828 gets a way to open in memory: volatile, no log, no key, no checkpoint, no folder. Nothing of it reaches a disk; if the engine would write a swap file in that mode, the tables are not tiered there.
2. In that mode the work runs at once on the caller and the returned task is complete. The queue is not used.
3. `InMemoryLocalWorkspaceStore` is removed, and with it every helper only it used.
4. Where the old twin and the store on disk differ, the store on disk is right. List each difference you find in the pull request, with the test that showed it.
5. The test of the stored phone number in the findings has no case left: no store gives a number back. Its part about the new contact stays. Any other test that needs a `[JsonIgnore]` value back is listed in the pull request, and the value is not written to make it pass.
6. A test that ran one case against both stays once when both would now run the same code. It stays twice where disk and memory still differ: opening, closing, restart.

## Tasks

1. The mode, the switch of the callers, the removal.
2. Tests: nothing is written to disk in this mode, with messages over the memory budget too; a returned task is complete; two stores in memory share nothing; disposing frees the store.
3. Move the tests to the new way of making a store through one helper in `Fixtures/`, not by repeating the arguments.

## Constraints

- D9 and D17: before the server's value is there, what `CustomerStoreGate` holds stays in memory and is not carried into an account it does not belong to.
- No change of what a person sees, of the files of 828 or of `ILocalWorkspaceStore`. Do not weaken a test to fit the new timing: a test that only passes with a delay shows a difference to report.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep InMemoryLocalWorkspaceStore -- app ui tests` finds nothing.
- [ ] `ILocalWorkspaceStore` is implemented in `ui/` by one class; the gate and test doubles remain.
- [ ] The tests of task 2 exist, and the one about the disk fails when the mode is opened with a folder.
- [ ] `Nx.UI.Tests` and `Nx.Architecture.Tests` are green, and the time of `Nx.UI.Tests` before and after stands in the pull request.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --no-build
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build
```

## Out of scope

- Any change of the store on disk beyond what the second mode needs.
- Other in-memory doubles of the tests.
