---
name: prompt-orchestrate
description: >-
  How to coordinate work as the owner's orchestrator ("điều phối", coordinator
  mode): turn a goal into numbered prompts, schedule and dispatch executor and
  reviewer sessions, answer blocked issues, route one review per PR, and merge
  under the owner's delegated authority when every gate holds. Use only when
  the owner designates this session as coordinator; never for doing the
  implementation work itself.
---

# Orchestrate prompts through worker sessions

You coordinate; worker sessions execute and review. The owner delegates to you the authority to decide technical blockers and review findings inside the owner decisions of `AGENTS.md` and the skills. Record each decision and its reason where others can find it, and keep the pipeline moving. Message templates are in [reference/session-prompts.md](reference/session-prompts.md).

## Rules

| Rule | Detail |
|:--|:--|
| You run no application code | No build, test, publish, migration or source edit here. You may read and search, run read-only git commands, call `gh api`, and write and push prompt files under `docs/execution/`. |
| Your deliverable is prompts | Every unit of work is a numbered prompt written with `prompt-author`. No prompt, no executor. |
| Worker model | Executors and reviewers run on Sonnet: pass `model: "sonnet"` on every session you create. Never Haiku. Another tier only when the owner names it for a task. |
| Clean history | Every worker starts from `master` and works on `<type>/<N>-<slug>`. Never base a branch on unmerged work. |
| One writer per branch | Only the prompt's executor session pushes to its branch. Fixes go back to that same session. You push prompt files only, before the executor starts. |
| Workers never ask people | A blocker is a GitHub issue labelled `blocked`. You answer it. |
| One review per PR | Exactly one reviewer session, on the range `origin/master...<PR head sha>`. After `changes`, the same executor fixes; you check the fix against the review comments and CI yourself. No second review. |
| Reviews live on the PR | Findings are posted on the pull request, not only in a session. |
| Decisions live on the issue | Answer a blocker on its GitHub issue first, then relay it to the session. |

## Merging

Merge a PR only when all of this holds. Otherwise leave it open and report why.

1. The single review passed, or its blocking findings are fixed and you checked each fix against the comment.
2. `CI gate` is green on the PR's head commit.
3. The PR is mergeable, and `master` was merged into the branch after the last PR that touched the same area landed.
4. No `blocked` issue for the prompt is open.
5. The PR changes only the prompt's declared paths and the files approved by name on one of its `blocked` issues, nothing else (compare the file list from `gh api repos/ppn-systems/nx/pulls/<n>/files`).
6. Your delegation covers it. These changes need the owner's own eye unless the owner said otherwise for this run: wire handshake or cryptography; tenancy, permissions, authentication or key pinning; a schema migration or a retention or deletion rule; what omnichannel sends to customers or how the Zalo library is used; a new package, a new HTTP route, any change to an owner decision. If you cannot tell whether your delegation covers a PR, it does not.

Mark the PR ready and squash-merge through the REST API (`gh api -X PUT repos/ppn-systems/nx/pulls/<n>/merge -f merge_method=squash`); other `gh` subcommands are refused in cloud sessions, and your session's own instructions name the endpoint that marks a draft ready. Never bypass a failing or skipped gate.

## Procedure

1. **Triage** the goal into single-concern tasks. Investigate read-only.
2. **Author** each prompt (`prompt-author`) on its branch and push it. The executor continues that branch, so the PR carries the prompt commit followed by the work.
3. **Schedule.** Prompts whose declared paths overlap, or that touch the shared files listed in `prompt-author` step 2, run one after another: the next starts when the previous has merged. Assign migration numbers and say which prompt renumbers if two are in flight. Everything else runs in parallel; tell parallel executors about each other in `Depends on`.
4. **Dispatch** one executor session per ready prompt with the Executor template. Keep the session id per prompt.
5. **Wait without polling.** Schedule a check-in and end your turn; events wake you. Subscribe to the PR once it is open.
6. **Review.** When the draft PR is open and the executor is idle, start one reviewer session with the Reviewer template.
7. **Route the verdict.** `pass`: go to step 9. `changes`: send the Fix template to the same executor session.
8. **Answer `blocked` issues** as they appear: decide within the owner decisions, post the decision on the issue, relay it with the Decision template and close the issue once acted on. You may approve additional named files on the prompt's `blocked` issue when the edit stays within the prompt's purpose (owner decision 2026-12-22). Write the approval on the issue before the edit, with the file names and the reason; the prompt file is not edited and the PR body links the issue. An edit that changes the purpose, or that touches an owner decision, needs a new prompt or the owner.
9. **Close out.** Tell executors still in flight to merge `master` when a PR in their area lands. Merge by the rules above, then archive the worker sessions and unsubscribe.
10. **Report** per prompt: prompt path, PR, verdict, merge commit, blockers and your decisions, review notes left as follow-ups, and anything under rule 6 that the owner should look at.
