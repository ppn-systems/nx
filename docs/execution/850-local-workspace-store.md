# 850 — The local store gets its name

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** nothing. 845 to 849 and 851 run at the same time; merge `origin/master` often, since this one touches about 97 files by one word.
> **Declared paths:**
> - every `.cs` file under `ui/`, `app/`, `socket/`, `tests/app/`, `tests/socket/` and `tests/architecture/` that names the class or the factory: only that name
> - `ui/Nx.UI.Storage/LocalStore/**`
> - `scripts/test-seconds.json`, `.agents/skills/avalonia-client/**`: only the name

**Skills:** `avalonia-client`, `csharp-conventions`, `testing`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. One class serves the disk and the memory since prompt 829 and still has the name of the disk.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. DiskLocalWorkspaceStore is also the in-memory store: call it LocalWorkspaceStore (CB08)

**What is wrong.** ui/Nx.UI.Storage/LocalStore/DiskLocalWorkspaceStore*.cs (10 partial files) is the only real ILocalWorkspaceStore. It has OpenAsync (disk) and OpenInMemory, and production uses it in memory in CustomerStoreGate.OpenStandIn and in the fallback of ServerConnectionGateway.OpenLocalStoreAsync; most tests use it in memory through MemoryStore. Its test class is already LocalWorkspaceStoreTests. StoredRoomPreview.cs still says 'Both stores apply it' from the time of two classes.

**Checked by a second reader.** True at the base commit: prompt 829 (#1123) made it the one class, on disk and in memory, and kept the old name. LocalWorkspaceStore is free, and its tests already carry that name. 97 .cs files and no other file name it. Purely mechanical.

**Do.** Rename DiskLocalWorkspaceStore (10 partials) to LocalWorkspaceStore and OpenAsync to OpenOnDiskAsync. Correct the comment 'Both stores apply it' in StoredRoomPreview.cs:16 and the names held as strings in tests/architecture. Run it when no client prompt is open.

**Mind.** None beyond the merge conflicts of a wide rename; run it when no client prompt is open.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Files, tables and keys on the device do not change, and no account has to sign in again.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
