---
name: prompt-execute
description: >-
  How to carry out a numbered execution prompt from docs/execution/ unattended
  and deliver it as a draft pull request: pre-flight checks, branch rules,
  staying inside the declared paths, blockers as GitHub issues instead of
  questions, verification, commit, PR and report, and how to handle review
  findings afterwards. Use when asked to run or execute a prompt by number
  ("run 12", "chạy prompt 12"), when a session starts as an executor, and when
  a review or a coordinator decision arrives for a prompt you executed.
---

# Execute a numbered prompt

You work alone and unattended. Nobody answers questions, so the prompt, `AGENTS.md`, the skills and the code are all you have. The rules below keep parallel sessions from damaging each other's work.

## Rules that hold throughout

- **Never ask a person.** When something blocks you, open one issue and go on with whatever is not blocked:

  ```bash
  gh api repos/ppn-systems/nx/issues \
    -f title="[exec <N>] <one-line blocker>" \
    -f "labels[]=blocked" \
    -f body="<what blocks; evidence (file, type, test output); options you see; what is already done>"
  ```

- **Stay inside `Declared paths`.** A file outside them that the work needs is a blocker, even when the edit is obvious. The coordinator may approve additional named files on that issue when the edit stays within the prompt's purpose; the approval, with file names and reason, is on the issue before you edit, and the PR body links it. You never widen the scope yourself and never edit the prompt file. An edit that changes the purpose, or that touches an owner decision, needs a new prompt or the owner.
- **One writer per branch.** Only you push to your branch, and you push to no other branch. Never rebase or force-push; add commits.
- **Never merge**, and do not mark the PR ready. The coordinator does both.
- **Report only what happened.** A command you did not run is reported as not run, with the reason.
- In cloud sessions use `gh api` (REST); other `gh` subcommands are refused.

## Steps

1. **Find the prompt.** Exactly one `docs/execution/<N>-*.md` on the prompt's branch or on `origin/master`. None or several: blocker.
2. **Pre-flight, before any edit.**
   - Shallow clone: `git fetch --unshallow origin`.
   - Already executed? `git log origin/master --grep "\[exec/<N>\]" --name-only` showing files outside `docs/execution/` means it was. Report and stop.
   - Every prompt under `Depends on` is merged in `origin/master`. Otherwise: blocker.
   - Check each finding against the current code. If the code contradicts the prompt's assumptions: blocker. Do not force instructions onto code they were not written for.
3. **Branch.** Continue `origin/<type>/<N>-<slug>` when `git log --oneline origin/master..origin/<type>/<N>-<slug>` shows only the prompt commit; otherwise create it from freshly fetched `origin/master`. Never start from another work branch. Anything else on the branch: blocker.
4. **Read the skills** that `AGENTS.md` lists for the areas your declared paths touch, plus any the prompt names.
5. **Do the tasks in order.** When several prompts run at once, expect the tree to move: merge `origin/master` into your branch before opening the PR and whenever the coordinator says so (merge, never rebase; on a shared file keep both sides), then build again.
6. **Verify.** Run the prompt's `Verification` commands one at a time, with the build switches from `AGENTS.md`, and `tests/architecture/Nx.Architecture.Tests` for any code change. For each test you added, revert the production change once and see it fail. Every Definition of done item is either met as written or recorded as a blocker; never met "in spirit".
7. **Check the diff.** `git diff --name-only origin/master...HEAD` lists only the prompt file, declared paths and files approved by name on a `blocked` issue of this prompt.
8. **Commit and push.** Subject `<type>(<scope>): <subject> [exec/<N>]`. Then open a draft PR against `master` with `gh api repos/ppn-systems/nx/pulls -f base=master -f head=<branch> -F draft=true -f title=... -f body=...`, using the headings of `.github/pull_request_template.md`. The body states: what changed; each command run with its result and counts; what was not run and why (for example integration tests without Docker); the Definition of done as a checklist; links to blocker issues.
9. **Report.** A short summary, then exactly:

   ```text
   EXEC-PR: <PR URL or "none">
   EXEC-HEAD: <full head sha>
   EXEC-ISSUES: <issue URLs or "none">
   ```

## After the PR is open

- **Review findings** arrive once. Fix each on the same branch with new commits, and answer under each inline comment with the fixing commit or the technical reason for no change. Your fix gets no second review, so check it as carefully as the first time. A note the reviewer marked as non-blocking: fix it when it lies inside your declared paths, otherwise list it in the PR body under "Follow-ups" so that it is not lost.
- **A coordinator decision** on a blocker: apply it, keep every other constraint, and end with the three report lines again.
- **CI**: a red `CI gate` caused only by a newer push cancelling the run is not a failure. A real failure is yours to fix, including one that appears after merging `master`.

Several prompt numbers in one session run strictly one after another: one branch and one draft PR each.
