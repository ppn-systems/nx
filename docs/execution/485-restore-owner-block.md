# 485 — The restore guide explains an erasure blocked for the last owner

> **Type:** docs
> **Scope:** deploy
> **Depends on:** 480 (on `master`)
> **Declared paths:**
> - `docs/deploy/restore.md`

Read the `identity-and-privacy` and `deploy-and-ci` skills first.

## Findings

Since prompt 480 an erasure also ends as `Blocked` when the member is the last active owner whose role has no expiry (`PostgresDataSubjectErasureStore`). Steps 7, 10 and 12 of `docs/deploy/restore.md` know `blocked` only as a legal hold. After a restore this matters in two ways:

1. An erasure that production completed can be refused in the restored database, because the dump is older than the appointment of the second owner. The member's data, password and owner role are then back, and a new request is refused too until another permanent owner exists.
2. The reverse: a request that production later blocked for this reason is still in an old journal file, and the replay carries it out when the restored database has another permanent owner.

## Tasks

1. Steps 7, 10 and 12 name both reasons, how the operator tells them apart with the commands and data the guide already uses, and what to do for each. For the last owner: another member becomes owner without an expiry, then the erasure is requested again, all before users come in.
2. Check against the code and the deploy files that every step can be done at that point of the guide, in particular how an administrator reaches the server before the tunnel is open. If the guide has no way, say so in the guide at the right step and move the task to where it is possible, still before users come in.
3. Keep the guide's language and form; no other rewrite.

## Definition of done

- [ ] Each statement about behaviour is read from the code, and the PR names the file for it
- [ ] `tests/architecture/Nx.Architecture.Tests` passes

## Verification

Build and test `tests/architecture/Nx.Architecture.Tests` as `AGENTS.md` describes.

## Out of scope

- Any code change.
