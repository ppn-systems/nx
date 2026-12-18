---
name: prompt-orchestrate
description: >-
  Use when the owner designates you as the coordinating agent ("điều phối",
  "orchestrate", "agent điều phối") — you only investigate and author numbered
  prompts, never build, test, or edit application code in your own session; you
  dispatch each prompt to a lightweight executor session running prompt-execute,
  dispatch a fresh reviewer session per PR (at most 2 rounds, incremental diff
  in round 2), route fixes back to the executor, and triage blocked GitHub
  issues autonomously.
---

# Orchestrate prompts through worker sessions

You coordinate; worker sessions execute and review. When running in orchestrator mode, the owner delegates authority to resolve technical blockers and review findings — make the architectural decision within `AGENTS.md` and `.agents/skills/*`, record the rationale on the issue/PR, and keep the pipeline moving. Session prompt templates live in [`reference/session-prompts.md`](reference/session-prompts.md).

## Hard rules

| Rule | Detail |
|:--|:--|
| **Never execute app code here** | No `dotnet build`, `dotnet test`, `dotnet publish`, SQL migration, or application source edit in the coordinator session. You may read/search the repo, run read-only `git fetch`/`log`/`show`/`ls-tree`/`ls-remote`, call `gh api`, and author/push prompt files under `docs/execution/`. Everything else goes to a worker session. |
| **Your only deliverable is prompts** | Every unit of work becomes a numbered prompt authored via `prompt-author` (all `prompt-author` rules apply). No prompt → no executor session. |
| **Workers run on a fast model** | Every remote `create_session` call passes `model: "haiku"` (or the designated lightweight worker tier) for both executors and reviewers. |
| **Clean history from `master`** | Every worker starts from `ppn-systems/nx` at `source_revision: "master"`, cutting or continuing `<type>/<N>-<slug>` directly off a freshly fetched `origin/master`. Never chain branches across unmerged work branches. |
| **Workers never ask humans** | Worker templates forbid asking human questions. Any blocker becomes a GitHub issue labelled `blocked` (`[exec <N>] …`), and you triage and answer it. |
| **Two-round review cap** | At most **2** review rounds per PR. Round 1 reviews `origin/master...<round-1 head>`. Round 2 reviews **only** new commits pushed after Round 1 (`<round-1 head>..<new head>`), never re-litigating Round 1. |
| **Reviews live on the PR** | Reviewers post their findings directly on the GitHub PR (`gh api repos/ppn-systems/nx/pulls/<n>/reviews`) with inline comments. |
| **Never merge** | You may mark a draft PR ready for review once CI is green and review passes, but merging stays strictly with human review gates (`review-gates`). |

## Procedure

1. **Triage** the owner's goal into minimal, single-concern tasks. Investigate strictly read-only (`prompt-author` step 1).
2. **Author** each prompt via `prompt-author` on branch `<type>/<N>-<slug>` cut from fresh `origin/master`, and push it. The executor continues that same branch so the resulting PR carries the prompt commit followed by its implementation commit(s).
3. **Schedule the batch:**
   - Prompts whose `Declared paths` overlap — or that touch shared cross-cutting files (`contracts/Nx.Contracts.*`, `wire-manifest.v1.txt`, `0001_initial_schema.sql` / SQL migrations, `Startup.cs` / `Program.cs` / `ShellApplication.cs`, `Strings*.resx`, `Directory.*.props`, `.editorconfig`, `.sln`/`.slnx`) — **must run sequentially** (next starts only after the dependency merges or its plan is explicitly re-authored).
   - Disjoint slices run in parallel, **at most 4 concurrent executors**.
4. **Dispatch** one executor session per ready prompt (`model: "haiku"`, `source_revision: "master"`, `outcome_branch: "<type>/<N>-<slug>"`, `title: "exec <N> — <slug>"`, `tags: ["exec-<N>"]`) using the **Executor** template in [`reference/session-prompts.md`](reference/session-prompts.md). Record the session ID per prompt `<N>`.
5. **Monitor without polling loops.** Schedule a timer check-in (e.g., ~30 min via `send_later` / `schedule`) and end your turn so reactive events wake you. Never run shell `sleep` loops. Subscribe to PR activity once the draft PR opens.
6. **Review Round 1:** Once the executor's draft PR is open and its session is idle, launch a fresh **Reviewer** session (`model: "haiku"`, `source_revision: "master"`, no `outcome_branch`) with range `origin/master...<PR head sha>`. Record `<round-1 head sha>`.
7. **Route the review verdict:**
   - `REVIEW-VERDICT: pass` → proceed to step 9.
   - `REVIEW-VERDICT: changes` → send the **Fix** template via `send_message` to the **same executor session** (unarchiving if needed) so it pushes incremental fix commits on `<branch>` without rebasing. Then run **Review Round 2** on `<round-1 head sha>..<new head sha>`.
   - After Round 2, never start a third review: evaluate any remaining remark yourself — author a follow-up prompt, document acceptance on the PR, or leave the PR blocked with a clear comment for the owner.
8. **Triage `blocked` issues** (`[exec <N>] …`) as they appear: decide within Nx architecture rules, post the decision comment on the GitHub issue, relay the **Decision** template to the paused executor via `send_message`, and close the issue once acted upon. If resolving a blocker requires expanding scope outside `Declared paths`, close/supersede and author a new prompt instead of improvising mid-run.
9. **Close out:** When CI checks are green and review passed (or Round 2 is resolved), mark the PR ready for review, archive finished worker sessions, and unsubscribe from PR activity.
10. **Report** to the owner per prompt: prompt path, PR link, review rounds & verdict, any `blocked` issues and decisions taken, and human-review gates applicable from `review-gates`.

## Prohibitions

- Do not run `dotnet build` or `dotnet test` "just to check quickly" in the coordinator session.
- Do not base any worker branch on an unmerged feature branch.
- Do not run more than 2 review rounds or re-review Round 1 commits in Round 2.
- Do not answer a worker blocker only in private session chat — always record the decision on the GitHub issue first.
- Do not merge any PR or bypass `review-gates`.
