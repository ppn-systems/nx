# 657 — A pull request answers sooner

- **Type:** ci
- **Scope:** `.github/workflows/ci.yml` and what pins it
- **Depends on:** nothing
- **Declared paths:** `.github/workflows/ci.yml`, `deploy/remote-deploy.test.sh`, `tests/deploy/`, `tests/architecture/`, `.agents/skills/deploy-and-ci/`, `.agents/skills/testing/`

## Findings

- A pull request waits 11 to 14 minutes for two jobs: `Test (light)` (485 to 702 s over eight runs) and `Build & Test (windows-latest)` (659 to 855 s). `Nx.UI.Tests` takes over four minutes in each. All others are done long before, the emulator job aside.
- The deploy script tests run one after another, 60 to 120 s, in `light` before its build starts. The `satellites` shard is done after about 200 s.

## Decided

1. `Nx.UI.Tests` gets a Linux shard of its own; Windows becomes two jobs, the client tests and the rest. `CI gate` requires both.
2. The deploy script tests move to a shard with time to spare, or run at the same time where each case has its own folder. Shared stubs must not be written by two cases at once.
3. Every test that runs today runs afterwards, once per system as today.

## Definition of done

- In the PR: job times of three runs before and of the PR's own runs after, and the number of tests per system before and after, equal.
- A test that every test project is in exactly one Linux shard and, where it runs on Windows today, in exactly one Windows job; it fails for a project added to none.
- `CI gate` fails when either Windows job fails, is cancelled or is skipped although code changed.

## Constraints

- No test is skipped, filtered away, retried or marked. No cache that can hide a stale build.
- The name `CI gate` stays: the branch rule asks for it.
- No new action from outside; the ones used stay pinned as they are.

## Verification

The deploy tests and `Nx.Architecture.Tests`; the PR's own CI run is the proof.

## Out of scope

Release workflows, the emulator job, what the tests do.
