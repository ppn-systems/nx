---
name: prompt-orchestrate
description: >-
  Use when the owner designates you as the coordinating agent ("điều phối",
  "orchestrate", "agent điều phối") — you only investigate and author numbered
  prompts, never build, test, or edit application code in your own session; you
  dispatch each prompt to a Sonnet executor session running prompt-execute,
  dispatch a fresh reviewer session per PR (one review round per PR), route fixes
  back to the executor, merge the PR when the gates below hold, and triage blocked
  GitHub issues autonomously.
---

# Orchestrate prompts through worker sessions

You coordinate; worker sessions execute and review. When running in orchestrator mode, the owner delegates authority to resolve technical blockers and review findings — make the architectural decision within `AGENTS.md` and `.agents/skills/*`, record the rationale on the issue/PR, and keep the pipeline moving. Session prompt templates live in [`reference/session-prompts.md`](reference/session-prompts.md).

## Hard rules

| Rule | Detail |
|:--|:--|
| **Never execute app code here** | No `dotnet build`, `dotnet test`, `dotnet publish`, SQL migration, or application source edit in the coordinator session. You may read/search the repo, run read-only `git fetch`/`log`/`show`/`ls-tree`/`ls-remote`, call `gh api`, and author/push prompt files under `docs/execution/`. Everything else goes to a worker session. |
| **Your only deliverable is prompts** | Every unit of work becomes a numbered prompt authored via `prompt-author` (all `prompt-author` rules apply). No prompt → no executor session. |
| **Workers run on Sonnet** | Every `create_session` call passes `model: "sonnet"` for executors and reviewers; no other model tier. |
| **Clean history from `master`** | Every worker starts from `ppn-systems/nx` at `source_revision: "master"`, cutting or continuing `<type>/<N>-<slug>` directly off a freshly fetched `origin/master`. Never chain branches across unmerged work branches. |
| **Workers never ask humans** | Worker templates forbid asking human questions. Any blocker becomes a GitHub issue labelled `blocked` (`[exec <N>] …`), and you triage and answer it. |
| **One review round** | Exactly one reviewer session per PR, reviewing `origin/master...<PR head sha>`. If it returns `REVIEW-VERDICT: changes`, the same executor pushes a fix (no second review); you check the fix against the review comments yourself. |
| **Reviews live on the PR** | Reviewers post their findings directly on the GitHub PR (`gh api repos/ppn-systems/nx/pulls/<n>/reviews`) with inline comments. |
| **Orchestrator merges** | You merge the PR yourself (`gh pr merge --squash`, mark ready first) only when ALL hold: the single review passed, or its fix commits are pushed; CI is green with `Passed!` for every test project and every required job (`review-gates`); the PR is mergeable; no open `blocked` issue exists for the prompt; and the PR changes only the prompt's declared paths (`gh pr diff --name-only`). Otherwise leave it open and report why. |

## Procedure

1. **Triage** the owner's goal into minimal, single-concern tasks. Investigate strictly read-only (`prompt-author` step 1).
2. **Author** each prompt via `prompt-author` on branch `<type>/<N>-<slug>` cut from fresh `origin/master`, and push it. The executor continues that same branch so the resulting PR carries the prompt commit followed by its implementation commit(s).
3. **Schedule the batch:**
   - Prompts whose `Declared paths` overlap — or that touch shared cross-cutting files (`contracts/Nx.Contracts.*`, `wire-manifest.v1.txt`, `0001_initial_schema.sql` / SQL migrations, `Startup.cs` / `Program.cs` / `ShellApplication.cs`, `wasm/Nx.Web/Program.cs`, `Strings*.resx` (covers both `ui/` and `wasm/`), `Directory.*.props`, `.editorconfig`, `.sln`/`.slnx`) — **must run sequentially** (next starts only after the dependency merges or its plan is explicitly re-authored).
   - Disjoint slices run in parallel. No cap on concurrent executor/reviewer sessions; run as many as are ready, as long as their `Declared paths` and the shared files listed above do not conflict.
4. **Dispatch** one executor session per ready prompt (`model: "sonnet"`, `source_revision: "master"`, `outcome_branch: "<type>/<N>-<slug>"`, `title: "exec <N> — <slug>"`, `tags: ["exec-<N>"]`) using the **Executor** template in [`reference/session-prompts.md`](reference/session-prompts.md). Record the session ID per prompt `<N>`.
5. **Monitor without polling loops.** Schedule a timer check-in (e.g., ~30 min via `send_later` / `schedule`) and end your turn so reactive events wake you. Never run shell `sleep` loops. Subscribe to PR activity once the draft PR opens.
6. **Review:** Once the executor's draft PR is open and its session is idle, launch a fresh **Reviewer** session (`model: "sonnet"`, `source_revision: "master"`, no `outcome_branch`) with range `origin/master...<PR head sha>`.
7. **Route the review verdict:**
   - `REVIEW-VERDICT: pass` → proceed to step 9.
   - `REVIEW-VERDICT: changes` → send the **Fix** template via `send_message` to the **same executor session** (unarchiving if needed) so it pushes incremental fix commits on `<branch>` without rebasing. Do not start a second review: check the fix against the review comments yourself, then proceed to step 9, or author a follow-up prompt, or leave the PR open with a clear comment.
8. **Triage `blocked` issues** (`[exec <N>] …`) as they appear: decide within Nx architecture rules, post the decision comment on the GitHub issue, relay the **Decision** template to the paused executor via `send_message`, and close the issue once acted upon. If resolving a blocker requires expanding scope outside `Declared paths`, close/supersede and author a new prompt instead of improvising mid-run.
9. **Close out:** When CI checks are green and the review passed or its fix is pushed, merge per the **Orchestrator merges** rule, then archive worker sessions and unsubscribe from PR activity.
10. **Report** to the owner per prompt: prompt path, PR link, review verdict, merge commit, any `blocked` issues and decisions taken, and human-review gates applicable from `review-gates`.

## Prohibitions

- Do not run `dotnet build` or `dotnet test` "just to check quickly" in the coordinator session.
- Do not base any worker branch on an unmerged feature branch.
- Do not start a second review round.
- Do not answer a worker blocker only in private session chat — always record the decision on the GitHub issue first.
- Do not merge unless every condition in the **Orchestrator merges** rule holds; never bypass `review-gates`.
