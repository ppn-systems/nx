---
name: prompt-execute
description: >-
  Use when asked to run, execute, or "chạy" one or more numbered execution
  prompts (e.g. "run 12", "chạy prompt 12 13") from docs/execution/ — run
  pre-flight checks, branch cleanly from origin/master, stay strictly inside
  declared paths, satisfy every Definition of Done item literally, never ask a
  human when unattended (blockers become GitHub issues labelled blocked),
  commit, open a draft PR, and report.
---

# Execute numbered prompts

## Steps

1. **Resolve** each prompt number `<N>` to exactly one file: `docs/execution/<N>-*.md` on the prompt's branch or `origin/master`. Zero matches or multiple matches → blocker (step 8).
2. **Pre-flight**, before making any edit:
   - If the clone is shallow (`.git/shallow` exists), run `git fetch --unshallow origin`.
   - Already executed? Check `git log origin/master --grep "\[exec/<N>\]" --name-only`. If a merged commit already touches paths outside `docs/execution/`, report it and stop.
   - Verify every prompt listed in `Depends on` is already merged into `origin/master` (`git log origin/master --grep "\[exec/<dep>\]"`). Not merged → blocker.
   - Re-read every `path:line` cited under `Findings`. If the code has drifted and contradicts the prompt's assumptions → blocker; never force-apply instructions written against stale code.
3. **Branch** `<type>/<N>-<slug>` from freshly fetched `origin/master`, or continue `origin/<type>/<N>-<slug>` **only** if `git log --oneline origin/master..origin/<type>/<N>-<slug>` contains solely the prompt-authoring commit. Never branch from another feature branch.
4. **Load the Nx skills** for the touched area from root `AGENTS.md` (`.agents/skills/<name>/SKILL.md`), **always** including `do-not-do`, `csharp-aot` (when touching C#), and `review-gates`.
5. **Execute the tasks in order**, staying strictly inside `Declared paths`. Before committing, verify `git diff --name-only origin/master...HEAD` contains only `docs/execution/<N>-<slug>.md` and files matched by `Declared paths`.
6. **Completion bar:** Run the prompt's `Verification` commands **sequentially** (never run `dotnet build`/`dotnet test` in parallel) plus `review-gates` Gate 1 for everything touched. Every Definition of Done checkbox must be met literally with `0 Warning(s), 0 Error(s)`, or recorded as a blocker. Never claim a command you did not run.
7. **Commit** `<type>(<scope>): <subject> [exec/<N>]`, push to `origin`, and open a **draft** PR against `master` using `.github/pull_request_template.md` headings (Summary, Type of Change, Review Gates, How to Test, and any blocker issue links).
8. **Never ask a human when running unattended.** When blocked, open one GitHub issue labelled `blocked` and stop work on that blocked item while finishing and pushing any unblocked items:

   ```bash
   gh api repos/ppn-systems/nx/issues \
     -f title="[exec <N>] <one-line blocker>" \
     -f "labels[]=blocked" \
     -f body="<what blocks; evidence path:line; options considered; what was completed>"
   ```

9. **Report:** summary of changes, exact commands run and pass/fail counts, Definition of Done checklist status, branch name, draft PR URL, commit SHAs, and any blocker issue URLs.

When given multiple prompt numbers in one session, run them strictly one after another — one clean branch from `origin/master` and one draft PR per prompt. Parallel dispatch across sessions belongs to `prompt-orchestrate`.

**Never edit an already-executed prompt.** A flawed prompt is superseded by authoring a new numbered prompt.
