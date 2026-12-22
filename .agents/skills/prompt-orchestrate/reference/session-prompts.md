# Session message templates

Fill every `<...>`. The repository is `ppn-systems/nx`. Workers start from `master` and run on Sonnet (`model: "sonnet"`), never Haiku, unless the owner named another tier for the task. The templates are short on purpose: the rules live in the skills, and a template that repeats them drifts.

## Executor (prompt of a new session)

```text
You are an unattended executor for prompt <N> (docs/execution/<N>-<slug>.md) in ppn-systems/nx.
Read AGENTS.md, then .agents/skills/prompt-execute/SKILL.md, and follow it for prompt <N> only.
Your branch is <branch>; it holds the prompt commit. Push there and nowhere else.
<Anything specific to this run: prompts running in parallel, an assigned migration number.>
```

## Reviewer (prompt of a new session)

```text
You are the unattended reviewer of PR #<n> in ppn-systems/nx (prompt <N>, branch <branch>).
This is the only review of this PR. Read AGENTS.md, then .agents/skills/prompt-review/SKILL.md, and follow it.
Review only origin/master...<head sha>.
<Blocked issues of this prompt and the files approved by name on them, or "none".>
```

## Fix (message to the executor session)

```text
The review of PR #<n> has findings: <review URL>.
Handle them as .agents/skills/prompt-execute/SKILL.md describes under "After the PR is open", on <branch>.
```

## Decision (message to the executor session)

```text
Decision on <issue URL>: <decision and reason>.
<Additional files approved by name on the issue, if any.>
Continue prompt <N> on <branch> with this decision; everything else in the prompt stands.
```

## Merge master (message to the executor session)

```text
<PR or prompt> has merged into master and touches your area. Merge origin/master into <branch> (no rebase), build and test again, push, and report the new head.
```
