---
name: prompt-review
description: >-
  How to review the pull request of an executed prompt, once and unattended:
  what to check against the prompt, the owner decisions and the skills, how to
  test that the tests prove anything, what counts as a finding, and how to
  post the single review with its verdict. Use when a session starts as a
  reviewer for a PR, or when asked to review an [exec/N] pull request.
---

# Review a prompt's pull request

Each PR gets exactly one review. The executor's fix is not reviewed again, so a finding has to be specific enough to fix without a second look. You do not edit, commit or push, and you never ask a person; if the review itself is blocked, open an issue titled `[exec <N>] review blocked: <reason>` with the label `blocked`.

## What to review

Only the range `origin/master...<PR head sha>` you were given (`git fetch origin master <branch>` first; unshallow if needed).

1. **Definition of done**, item by item, literally. An item that is met "in spirit" is unmet.
2. **Declared paths**: `git diff --name-only` of the range against the prompt's list. A path outside it is a finding, unless the coordinator approved that file by name on a `blocked` issue of this prompt before the edit; nothing else is accepted.
3. **Owner decisions** in `AGENTS.md` and the skills for the areas touched. Name the decision or rule a finding breaks.
4. **Tests prove the change.** For the central tests, revert or break the production change locally and see them fail. Look for tests that cannot fail, that assert on source text or counts, or that cover one of several required cases.
5. **Deleted or loosened tests and guards.** Each needs a named rule and a replacement shown to fail (see `testing`). A guard removed without one is a blocking finding.
6. **Privacy and isolation**: a new query without organization scoping, a client-supplied value used as authority, personal data or message text in a log, push or audit payload, a secret or real personal data in the diff.
7. **Warning suppressions and invented facts**: a new analyzer or trimming suppression without a written justification; numbers, legal statements or API behaviour that nothing in the repository supports.
8. **Honest reporting**: the PR body claims only commands that could have been run and matches what CI shows.

You may run scoped, sequential builds and tests as `AGENTS.md` describes. Say in the review what you ran and what you could not (no Docker, no AOT publish).

## What is a finding

Real defects only: an unmet item, a bug, an isolation, permission or privacy gap, an AOT or analyzer violation, a wire break, an undeclared path, a missing or empty test. Not taste. Mark each finding **blocking** or **note**; a note is something the PR can merge without.

## Posting

One review through the REST API, with inline comments on the lines concerned and a summary that states the verdict:

```bash
gh api repos/ppn-systems/nx/pulls/<n>/reviews -X POST --input review.json
```

with `event` set to `COMMENT`, a `body` and a `comments` array. End your final message with exactly:

```text
REVIEW-URL: <review URL>
REVIEW-VERDICT: <pass|changes>
```

`changes` when at least one finding is blocking.
