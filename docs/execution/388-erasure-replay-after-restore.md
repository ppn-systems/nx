# 388 — Repeat erasures after a database restore

> **Type:** feat
> **Scope:** deploy, privacy
> **Depends on:** none
> **Declared paths:**
> - `deploy/backup/**`, `deploy/docker/db-backup.Dockerfile`, `deploy/docker-compose.yml` (service `db-backup` only)
> - `tests/deploy/**`, `tests/architecture/Nx.Architecture.Tests/DbBackupDeploymentWiringTests.cs`
> - `server/Nx.{Abstractions,Application,Infrastructure,Host}/**`: only data-subject code, for task 1
> - `tests/server/**`: only data-subject tests and doubles
> - `docs/deploy/restore.md`, `docs/deploy/secrets-and-variables.md`, `docs/pdp-compliance.md`
> - `.agents/skills/identity-and-privacy/**`, `.agents/skills/deploy-and-ci/**`: only statements this change makes wrong

## Context

The owner approved closing this gap on 2026-12-22. A restored dump brings back personal data that was erased after the dump was made. Under the Vietnam PDP law it must be erased again before users return.

## Findings

- Verified: step 8 of `docs/deploy/restore.md` says to replay the erasure log. No such log and no tool exist; prompts 143 and 165 left them out.
- Verified: erasure requests are rows of `data_subject_request` in the same database, so a restore loses exactly the requests that must be repeated.
- Verified: `DataSubjectWorker` runs every queued row through `DataSubjectErasureRunner`, which is idempotent. A replay therefore only has to queue the missing rows.
- Verified: kinds are member, contact and group-sender erasure. For a group sender, `subject_provider_user_id` is set to null when the request reaches a terminal status, so a finished request can no longer be repeated from the table.
- Verified: `deploy/backup/backup.sh` runs in `db-backup`, encrypts with `age` before upload, uploads and verifies, applies retention per object kind, and has shell tests in `tests/deploy/backup.test.sh`.
- Hypothesis: a new object kind and a shorter interval fit into the `loop` mode without a second container.

## Tasks

1. Keep `subject_provider_user_id` of a completed group-sender erasure for at most 48 hours after completion, then have the existing worker clear it. All other terminal states clear it as today.
2. Erasure journal: `db-backup` writes, encrypts and uploads the erasure requests of all organizations to `<prefix>erasure-journal/` at start, every 15 minutes when there is something new, and in every backup cycle. A file holds only what a replay needs: request id, organization id, kind, subject ids, the provider user id of a group sender, requester id and times. It includes requests that are accepted but not finished, and leaves out exports and blocked requests. A failed upload is logged and tried again; it never stops the daily dump.
3. Keep journal files at least as long as the oldest dump that retention can keep, including monthly and pre-deploy dumps, and delete older ones.
4. Replay tool in `deploy/backup/`: it takes the decrypted journal files, and queues in the restored database every request that the database does not know and whose subject exists there. It can be run twice without a second effect. It prints counts only: queued, already known, subject absent, and those it cannot repeat, with the request ids of the last group. A requester who does not exist in the restored database must not cause an erasure to be skipped.
5. A check command that fails until no erasure is queued or running, and that reports blocked and failed ones.
6. Rewrite the restore steps: fetch and decrypt the journal, replay before anyone can connect, start the stack without the public tunnel, wait for the check, then open it. State what remains uncovered (requests accepted after the last journal upload; the operator with no backup configured). Add the replay to the quarterly drill.

## Constraints

- Logs carry counts and request ids only: no provider user id, name, bucket, key or password. The plaintext journal never touches the disk of the host, as with the dump.
- No new secret and no new required variable. No HTTP endpoint. No change to who can read what: the application role gets no new right.
- `data_subject_request` stays without `DELETE`.
- Do not change a migration that exists. A new one is allowed if task 1 needs an index.
- Documentation in Vietnamese, as the rest of `docs/deploy`.

## Definition of done

- [ ] An automated test against real PostgreSQL shows the whole path: dump, erase one member, one contact and one group sender, journal, restore the older dump, replay twice, worker run, and the personal data is gone again. If the environment has no Docker, the test runs in CI and the PR says so.
- [ ] Shell tests cover: nothing new means no upload, a failed upload is retried, retention never removes a journal that a kept dump needs, and the log holds no provider user id.
- [ ] A server test shows that the provider user id is present before and absent after 48 hours.
- [ ] `docs/deploy/restore.md` holds only commands that exist and were run once in this work or in the test.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
bash tests/deploy/run.sh
```

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Backup of the media bucket, point-in-time recovery, and messages recalled after the dump.
