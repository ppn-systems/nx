# 383 — Research and rewrite the agent instructions and skills

> **Type:** docs
> **Scope:** `AGENTS.md`, `.agents/skills`
> **Depends on:** nothing; 379 and 380 change single lines of the same files in parallel
> **Declared paths:**
> - `AGENTS.md`, `CLAUDE.md`, `.agents/**`, `.claude/**`
> - `ARCHITECTURE.md`, `CONTRIBUTING.md`, `docs/*.md`, `docs/agents/**`, `wasm/Nx.Web/README.md`: only to receive content that moves out of the instructions, or to fix a link

## Context

The owner wants the instructions for AI agents rewritten from nothing, based on current public knowledge and your own assessment. No form, length or structure is prescribed. The current files are input, not a model to keep.

## Findings

- Verified: `AGENTS.md` has about 1,500 words and is loaded in every session. `.agents/skills` has 13 skills in 43 files, about 52,000 words.
- Verified: agents that work here are mostly unattended sessions of a mid-size model that execute one prompt each, plus an orchestrator, reviewers and people who work interactively.
- Verified: 25 of the last 80 commits on the reachable history of prompt 380's branch touch `.agents/`.
- Verified: tests find the repository root through the file `AGENTS.md`; the file has to stay at the root. `CODEOWNERS` and `ci.yml` name these paths too.

## Tasks

1. Research on the internet how agent instructions and skills are best written today: vendor documentation, the open specifications for skills and for `AGENTS.md`, published measurements, and well-made public repositories. Read the pages themselves. Separate measured results from opinion, look for sources that disagree, and note the date of each.
2. Assess the current files from several independent angles: when each skill is triggered, what an agent does better with it than without it, which statements are wrong or stale against the code, duplication, contradictions, cost in context, how often they need edits and why, and what is missing. The git history, `docs/execution/`, closed issues and PR reviews show where agents really failed.
3. Derive your own criteria from 1 and 2, and decide the structure from them. Compare at least two different structures before you choose.
4. Rewrite everything. Add the skills that are missing, and merge or remove what does not earn its place. Take each fact from the code or an owner decision, not from the old text.
5. Test the result: give fresh Sonnet sub-agents a few realistic tasks of this repository, read-only or in scratch copies, once with the old and once with the new instructions, without telling them which. Include whether the right skill is chosen from its description. Fix what fails. Report the numbers, also when they do not favour the new version.

## Constraints

- The locked owner decisions in `AGENTS.md` (architecture, scope, security, privacy, tenancy, Zalo limits) keep their meaning. They may move or be worded differently, but none may be dropped, weakened or widened. The PR lists each old decision with its new place.
- The safety rules of the prompt workflow stay in force: one writer per branch, one review per PR, merge only on green CI and with the owner's authority, `blocked` issues in place of questions, declared paths.
- Do not copy text from other repositories. No private repository, secret, personal data or model identifier in the files.
- No code, test or workflow change. If the best design needs one (for example a CI check of the skills), describe it in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The PR states the criteria, the sources with links and dates, the structures compared and why one was chosen.
- [ ] Every old locked decision is mapped to its new place.
- [ ] Every path, type, command and link that the new files name exists in the repository; checked by a script, with its output in the PR.
- [ ] The results of task 5 are in the PR, with task, setup, number of runs and outcome.
- [ ] Size before and after, in total and for what every session loads, is in the PR.

## Out of scope

- Older files in `docs/execution/`, and product decisions.
