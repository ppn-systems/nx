# 539 — One failing retention step does not stop the others

> **Type:** fix
> **Scope:** retention
> **Depends on:** 537 (the last step added to the pass)
> **Declared paths:**
> - `docs/execution/539-retention-step-isolation.md`
> - `server/Nx.Application/Retention/**`
> - `server/Nx.Host/Retention/**`
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**`

## Findings

1. `RetentionPurgeService.PurgeOrganizationAsync` runs its steps one after another in one method. A step that throws, for example at the 30 s `statement_timeout` of the store, ends the pass of that organization, and every later pass ends at the same place.
2. The last step deletes the queued objects from the bucket. When an earlier step fails for good, nothing of that organization is deleted any more: the files of recalled messages, of expired messages and of an erasure asked for under the PDP law stay. Only an error per organization is logged; it does not say which step failed.
3. The reviews of 534 and 537 each found a statement that would have caused this.
4. The method holds the same batch loop about ten times.

## Tasks

1. Each step of an organization runs on its own: a failure is logged with the organization id and the name of the step, never with a message text, an object key or a personal datum, and the next step runs. Cancellation still ends the pass at once.
2. Steps that depend on each other stay together: find out which do, and name them in the PR.
3. The pass result and its log line stay truthful: a pass with a failed step does not look like a clean one.
4. One batch loop, used by every step. Keep the order of the steps, the batch sizes and the limits.

## Definition of done

- For each step in turn, a test where only that step fails: every other step ran, the queued objects were deleted, and the log names the step.
- Cancellation inside a step stops the pass and is not logged as a failure.
- Another organization is not affected.

## Constraints

- Skills: `identity-and-privacy`, `csharp-conventions`, `testing`.
- No catch that hides a failure from the operator, and no retry inside a pass.

## Verification

Build and test `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Architecture.Tests`.

## Out of scope

- The SQL of the steps and what they select.
