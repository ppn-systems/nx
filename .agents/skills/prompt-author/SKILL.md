---
name: prompt-author
description: >-
  How to write a numbered execution prompt under docs/execution/ for another
  session to carry out unattended: investigate first, pick the number, scope
  one concern, find every path the work must touch, write a Definition of done
  that can be checked, and never execute it yourself. Use when asked to write,
  draft or plan a prompt ("viết prompt", "soạn prompt") rather than implement
  the change, or when acting as coordinator.
---

# Author an execution prompt

A prompt is executed by an unattended session that cannot ask you anything. It has `AGENTS.md` and the skills, so do not repeat them: write what only your investigation knows. Recent prompts that worked are short. They state findings, outcomes and the plausible wrong result, and leave the design to the executor.

## Steps

1. **Investigate, read-only.** Read the code and the skills for the area. Separate what you verified from what you suspect, and name types and methods rather than line numbers (lines drift before the executor starts). Check `git log --oneline origin/master -- <paths>` and earlier prompts for the same area.
2. **One concern per prompt.** Files that many prompts touch get their own prompt, or an explicit `Depends on`, because two prompts editing them in parallel collide:
   - wire contracts and their golden files (`contracts/`, `tests/contracts/Nx.Contracts.Tests/*.txt`);
   - migrations and the tests pinned to the migration set (`postgres-and-tenancy`);
   - composition roots: `server/Nx.Host/Startup.cs`, `server/Nx.Host/Program.cs`, `app/Nx.Shell/ShellApplication.cs`, `wasm/Nx.Web/Program.cs`;
   - localization: `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`, `wasm/Nx.Web/Resources/Strings*.resx`;
   - build and CI configuration: `Directory.*.props`, `.editorconfig`, `Nx.sln`, `**/*.slnx`, `.github/workflows/`.
3. **Find the declared paths with a method, not from memory.** Two thirds of all blockers so far were a path the prompt did not declare. For the planned change, walk this list and declare what applies:
   - the "files that change together" lists of the area skills (`wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `omnichannel`, `avalonia-client`, `admin-portal`, `deploy-and-ci`);
   - every implementer of an interface you change, including the in-memory doubles under `tests/` and `FakeWorkspaceSession`;
   - the composition root and the `.csproj` that must reference new code; `Internal/Logging.cs` when the change logs;
   - tests and fixtures that stop compiling when a signature changes (search for callers);
   - pinned lists and golden files the change must update (migration lists, schema snapshot, wire goldens, CI shard lists, allow-lists in guard tests);
   - both resx files for any visible text.
   Declare a glob for a test folder rather than single files when new tests are certain.
4. **Number.** `git fetch origin master`; N is the highest number in `git ls-tree --name-only origin/master docs/execution/` plus one, and above every number on an open prompt branch (`git ls-remote origin "refs/heads/*/[0-9]*-*"`). Check again right before committing.
5. **Write** `docs/execution/<N>-<slug>.md` from [reference/prompt-template.md](reference/prompt-template.md).
6. **Check your own prompt.**
   - Each Definition of done item names something observable: a status, a field value, a test by name, a command's result. Not "works" or "no regressions".
   - Tasks, Definition of done and existing tests agree. Run every search the Definition of done relies on against `master` now, and check the planned design against the architecture tests that guard the area; contradictions here were the second cause of blockers.
   - No item pins a line count, a method count or the text of one source file. Ask for a structural or behavioural assertion.
   - Constraints name the owner decisions (by number) and the most plausible wrong fix.
   - Verification commands are single `.csproj` commands, in the order to run them.
   - Nothing in the prompt restates `AGENTS.md`: no build flags, no Docker note, no merge rule.
7. **Commit** on `<type>/<N>-<slug>` cut from freshly fetched `origin/master`: `docs(execution): prompt <N> — <subject> [exec/<N>]`. Push the branch.
8. **Never execute the prompt you wrote**, and never edit a prompt that has been executed. A flawed prompt is replaced by a new number.

Report the prompt path, a two-sentence summary and what you left out of scope.
