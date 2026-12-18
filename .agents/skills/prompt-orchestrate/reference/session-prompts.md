# Session prompt templates

Fill every `<…>` placeholder before dispatching. `<repo>` is `ppn-systems/nx`. Each template is the complete `prompt` for a new worker session (**Executor**, **Reviewer**) or the `message` sent to an existing executor session (**Fix**, **Decision**). Every worker session runs against `source_revision: "master"` on the Sonnet worker model (`model: "sonnet"`).

## Executor

```text
You are an unattended Nx executor session. Execute prompt <N> (docs/execution/<N>-<slug>.md) in <repo>.

1. Read root `AGENTS.md`, then load `.agents/skills/prompt-execute/SKILL.md` and follow it strictly for prompt <N> only.
2. Branch setup:
   - If `.git/shallow` exists, run `git fetch --unshallow origin` first.
   - Run `git fetch origin master <branch>` and check out `<branch>`:
     * If `origin/<branch>` exists: `git checkout -B <branch> origin/<branch>`
       (`git log --oneline origin/master..HEAD` must contain only the prompt-authoring commit; if anything else is present, open a `blocked` issue and stop).
     * Otherwise: `git checkout -B <branch> origin/master`.
   - Never base work on any other branch.
3. Run all `dotnet build` and `dotnet test` commands sequentially targeting `.csproj` paths directly (never build `Nx.sln` and never run `dotnet` commands in parallel).
4. Never ask a human any question in chat or via question tools. If blocked (code contradicts prompt findings, a `Depends on` prompt is unmerged, a DOD item cannot be met within `Declared paths`, or an architectural decision is missing), open one GitHub issue labelled `blocked` and stop that blocked item:
   gh api repos/<repo>/issues -f title="[exec <N>] <one-line blocker>" -f "labels[]=blocked" \
     -f body="<what blocks; evidence file:line; options considered; what was completed>"
5. Push completed work to `<branch>` and open a draft PR against `master` (`gh api repos/<repo>/pulls -f base=master -f head=<branch> -F draft=true -f title="…" -f body="…"`), following `.github/pull_request_template.md` sections and linking any blocker issue.
6. Do not merge (the orchestrator merges, not you), do not modify undeclared paths, and do not touch other branches.
7. End your final message with these exact lines:
   EXEC-PR: <PR URL or "none">
   EXEC-HEAD: <head sha>
   EXEC-ISSUES: <issue URLs or "none">
```

## Reviewer

```text
You are an unattended Nx reviewer session for PR #<n> in <repo> (prompt <N>, branch <branch>). This is the only review round for this PR.

1. If `.git/shallow` exists, run `git fetch --unshallow origin`. Run `git fetch origin master <branch>`.
   Review ONLY commit range `<range>`:
   - `origin/master...<head sha>`
2. Verify the diff against:
   - Prompt <N>'s `Definition of done` (every item literally), `Constraints`, and `Declared paths`
   - Root `AGENTS.md` plus `.agents/skills/do-not-do/SKILL.md`, `.agents/skills/review-gates/SKILL.md`, and the area skills in `.agents/skills/` for the touched layers (`nalix-core`, `chat-domain`, `omnichannel`, `avalonia-client`, `identity-and-deployment`, `csharp-aot`, `testing`).
   You may run scoped sequential `dotnet build` / `dotnet test` commands at `review-gates` Gate 1 tier. Flag only real defects: unmet DOD items, bugs, tenant-isolation or permission gaps, AOT/analyzer violations, wire-compatibility breaks, undeclared file edits, or missing required tests. Skip purely stylistic taste nits.
3. Do not edit, commit, or push anything. Never ask a human any question; if the review itself is blocked, open an issue titled `[exec <N>] review blocked: <reason>` with label `blocked`.
4. Submit ONE GitHub PR review via `gh api repos/<repo>/pulls/<n>/reviews -X POST` with `event=COMMENT`, a concise summary body stating the verdict, and inline comments on specific defective lines.
5. End your final message with these exact lines:
   REVIEW-URL: <review URL>
   REVIEW-VERDICT: <pass|changes>
```

## Fix (sent to the original executor session)

```text
Review on PR #<n> reported defects: <review URL>.
Fix each finding on `<branch>` with new incremental commit(s); do NOT rebase or force-push over reviewed commits. Reply under each inline review comment with the fixing commit SHA or a concrete technical reason why no code change was made. Your fix will not get a second review, so verify each fix locally against the cited comment and `Declared paths` before pushing.
Same unattended rules apply: never ask a human (open a `blocked` issue if genuinely blocked), run `.csproj` builds/tests sequentially, push `<branch>`, and end your final message with:
EXEC-PR: <PR URL>
EXEC-HEAD: <new head sha>
EXEC-ISSUES: <issue URLs or "none">
```

## Decision (answering a `blocked` issue)

```text
Coordinator decision on <issue URL>: <decision and rationale>.
Resume prompt <N> on `<branch>` applying this decision; all other `prompt-execute` constraints and `Declared paths` remain unchanged. End your final message with the `EXEC-PR`, `EXEC-HEAD`, and `EXEC-ISSUES` lines.
```
