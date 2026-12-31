# 806 — Find out why a Zalo backfill test never ended, and fix the cause

> **Type:** fix
> **Scope:** `satellites`
> **Depends on:** 753 (merged). In parallel: 754 (the app; no shared file)
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/`, `satellites/Nx.Satellites.Runtime/`
> - `tests/satellites/`

Read issue https://github.com/ppn-systems/nx/issues/1058 and the skills `omnichannel`, `csharp-conventions` and `testing` first.

## Findings

- Run 52950262344, job `Test (satellites)`, head 271fcc76: 889 tests of `Nx.Connector.Zalo.Tests` passed, then nothing for 5 minutes until the host was killed. The blame file names `ZaloCallDeadlineTests.BackfillCall_WithoutAnAnswer_EndsThePass_IsNotRepeated_AndTheNextPassRuns`. A re-run of the same head passed.
- The waits in the test have limits of seconds in real time, so an endless wait must be somewhere without one, for example `ZaloAccountRuntime.DisposeAsync` after a pass that never got its answer. That would also be a connector that cannot stop an account, or a deploy that waits for its container until it is killed.

## Tasks

1. Reproduce it: the test alone in a loop, both cases, under processor load and with few threads in the pool. Take a dump or the stacks of a hung process and name the place that waits. Reading alone is not a proof.
2. Fix the cause where it is. If it is in the connector: stopping an account and stopping the process end in a bounded time although a provider call never answers, and nothing is sent twice after that. If it is in the test: fix the test and show why the connector cannot hang there.
3. Look for the same shape at the other calls of this class and in `Nx.Satellites.Runtime`, and fix or name what you find.

If it cannot be reproduced after a serious try (say how many runs, with which load), do not guess a fix: report on the issue what was tried and what is ruled out, give every wait on the path a limit only where production needs one, and stop there.

No provider request, no longer limits, no skipped or loosened test.

## Definition of done

- The place of the hang is named with its stack, and a test fails without the fix, or the issue holds the result of task 1.
- The class passes 200 times in a row under the load that made it hang.
- Satellite tests and `tests/architecture/Nx.Architecture.Tests` pass. A draft pull request with green `CI gate`.
