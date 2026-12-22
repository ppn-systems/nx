# 404 — Make the server identity backup work

> **Type:** fix
> **Scope:** deploy
> **Depends on:** 388 (PR #522, same shell tests and documents; start from a `master` that holds it)
> **Declared paths:**
> - `deploy/docker/db-backup.Dockerfile`, `deploy/docker/host.Dockerfile`, `deploy/docker-compose.yml` (service `db-backup` only), `deploy/backup/**`
> - `tests/deploy/**`, `tests/architecture/Nx.Architecture.Tests/DbBackupDeploymentWiringTests.cs`
> - `docs/deploy/README.md`, `docs/deploy/restore.md`
> - `.agents/skills/deploy-and-ci/**`: only statements this change makes wrong

## Context

Every client pins the server's X25519 key (D2). If the volume with `host.cert` is lost and no backup exists, every client has to trust a new key by hand. The daily identity backup is meant to prevent that.

## Findings

- Verified: `host.Dockerfile` runs the Host as uid 1654 and gives it the identity volume. `db-backup.Dockerfile` runs as uid 70. Compose mounts the volume read-only with `cap_drop: [ALL]`.
- Reported by the executor of 388 from a running stack with a locally built Host image: `host.cert` has mode 600 and owner 1654, and every daily cycle logs `FAILURE tar rc=1`. Reproduce it first.
- Verified: `docs/deploy/restore.md` and `docs/deploy/README.md` only say that uid 70 must be able to read the file; nothing makes that true.
- Verified: the shell tests run `backup.sh` as one user on a sandbox directory, so they cannot see the problem.
- Verified: `db-backup` reaches PostgreSQL over the network with a password; it does not need uid 70 for that. Nothing has been deployed to production, so an existing spool volume needs no migration.
- Hypothesis: running `db-backup` as uid 1654, with `/spool` owned by it, is the smallest fix.
- Verified (review of PR #522): `restore.md` does not say that a request which was journaled while queued and blocked by a legal hold afterwards is still in the older journal file. The replay reads all files, so once the hold is released it runs an erasure that never ran before.
- Verified (same review): the quarterly drill restores into a temporary `postgres` container, but `backup.sh replay` and `check` connect only to host `postgres`; no command shows how to run them against the drill database.

## Tasks

1. Make `db-backup` able to read the identity volume. The private key stays unreadable for every other uid: do not widen the file mode, add a capability, run as root or mount the volume writable.
2. Check that `pg_dump`, `aws` and `age` work for the chosen uid, which may have no passwd entry and no home directory.
3. A failed identity archive must not stop the database dump or the erasure journal, and must be visible in the log as a failure. Keep that if it already holds.
4. Correct the documents, including the owner and mode a restored `host.cert` needs so that the Host can read it.
5. Correct `restore.md` for the two review findings: warn the operator about the blocked request, and give a drill step that works as written. Run the drill commands once if Docker is available.

## Constraints

- No key content, bucket name or password in a log or a test output.
- No new secret and no new required variable. Documentation in Vietnamese, as the rest of `docs/deploy`.

## Definition of done

- [ ] A test creates an identity file with the owner and mode the Host gives it, runs the identity archive as the user of the `db-backup` image, and finds the file in the archive. It fails with the present image user. If it needs Docker or root it runs in CI, and the PR says whether it ran.
- [ ] An architecture test ties the uid of `db-backup` to the uid that owns the identity volume in `host.Dockerfile`, instead of pinning the number 70.
- [ ] The PR body shows the failure before and the success after, without key content.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
bash tests/deploy/run.sh
```

```pwsh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Backup of the media bucket, and any change to how the Host creates or stores its key.
