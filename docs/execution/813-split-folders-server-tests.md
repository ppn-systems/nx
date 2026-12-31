# 813 — Split the folders of the server tests

**Skills:** `csharp-conventions`, `testing`, `postgres-and-tenancy`.
**Depends on:** nothing open. 812, 817 and 818 run at the same time in the other test projects, `wasm/` and `ui/`. 814 to 816 (server) wait for this one.

## Why

The owner decided on 2026-12-31: folders that hold too many files are split by feature, over the whole codebase, in ten pull requests (812 to 821). This is number 2. A folder holds one feature, about 5 to 20 files, under the same name in production, view models and tests.

## Findings

- The mapping is finished and was tried on a clone: `pr-2-server-tests.tsv` on the branch `tools/folder-moves`, about 543 files. `movefolders.py` next to it moves the files and makes namespaces, usings, AXAML names and paths in guards follow.
- Get them without touching your branch: `git fetch origin tools/folder-moves && mkdir -p /tmp/folders && git archive FETCH_HEAD | tar -x -C /tmp/folders`. They are never committed to your branch.
- The mapping was made at `d90bb263`. A file that came or went since is an ERROR of `check`, or stays behind in a split folder: give it a line in your copy, in the folder of its feature, and list it in the pull request.

## Decided

1. **Nothing but places changes:** paths, namespaces, usings, and the strings that name them. No type, member, wire name, database name, text or behaviour. Better names come in later prompts.
2. Two commits first: the pure move (`move`, every file a 100 % rename), then `edit` and what `fix` did. Hand edits get a third commit of their own, because the reviewer runs the tool again and reads only the difference.
3. The mapping decides the folders. If a target cannot work, take the nearest one that does and say why.
4. By hand: `postgres-and-tenancy/SKILL.md` names the three migration tests; they are now in `Persistence/Migrations/`. `Snapshots/schema-catalog.txt` stays.
5. `scripts/test-seconds.json` follows; the marks `serial` stay on the same classes.

## Tasks

1. `python3 -I /tmp/folders/movefolders.py --repo . check <mapping>`; settle every ERROR.
2. `move`, commit. `edit`, read each `look` line it prints. Build the projects concerned with `-c Release` into a log, `fix <log>`, build again until green (three rounds were enough). Commit.
3. The hand edits. Commit.
4. Search for what no compiler sees: old paths and old namespaces in `.github/`, `scripts/`, `deploy/`, `.agents/`, `CODEOWNERS`, documents outside `docs/execution/`, strings in tests, `InternalsVisibleTo`, path patterns in `ci.yml`. A test that reads a folder must still find files there; one that would now check nothing gets its new folder and an assertion that it found files.
5. When `master` was merged in: `check` again, because a new file may have arrived in an old folder.

## Declared paths

`tests/server/**`. Plus: any file whose usings, namespace names or paths follow a move, `tests/architecture/**`, `scripts/test-seconds.json`, `.agents/**` and `.github/**` only for a moved path. Not `docs/execution/` apart from this file, no migration script, no contract file, no package.

## Constraints

- No test is deleted, skipped or loosened; the number of tests before and after is the same (state it).
- Guards on tenancy, privacy, wire and layers check at least what they checked before.
- Folders of the other nine prompts stay as they are.

## Definition of done

- [ ] The first commit holds only 100 % renames
- [ ] `movefolders.py folders 25` names no folder this prompt splits
- [ ] No old path or namespace is left outside `docs/execution/` (say what you searched)
- [ ] `Nx.Application.Tests` and `Nx.Host.Tests` pass (integration tests in CI), the Sidecar tests build
- [ ] The architecture tests and `python3 .agents/check_instructions.py` pass
