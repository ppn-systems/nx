# 720 — New files in the self-host store are encrypted

> **Type:** feat
> **Scope:** `deploy`, storage tests, documents
> **Depends on:** 713 (same Compose files) and 714 (you correct its sentences about encryption), both merged. **717 waits for this prompt.** In parallel: 716, which shares `docs/pdp-compliance.md`, and 719.
> **Declared paths:**
> - `deploy/` (Compose files, `.env.example`, `seaweedfs/`, `remote-deploy.sh`, `deploy-lib.sh`, `resolve-features.sh` and their tests)
> - `.github/workflows/deploy.yml`, `.github/workflows/ci.yml` (only steps and limits for your tests in the `satellites` shard), `scripts/gh-bootstrap-environments.sh`
> - `tests/deploy/`, `tests/satellites/Nx.Sidecar.Tests/`, `tests/architecture/Nx.Architecture.Tests/`
> - `docs/deploy/`, `docs/pdp-compliance.md`, `README.md`, `ARCHITECTURE.md`, `SECURITY.md`, `.agents/skills/deploy-and-ci/SKILL.md`

## Context

D17 asks for encryption at rest. The self-host store (SeaweedFS 4.58) writes files in clear, and 714 and 717 bring ID cards and health certificates. Clients use it directly through signed links, so the store itself has to encrypt.

**Chosen:** SSE-S3 of SeaweedFS with a key from the deployment, applied through the **default encryption of the bucket**.

**Rejected:**

- `-filer.encryptVolumeData`: no key to lose, but each file's key lies in clear in the metadata on the same volume.
- SSE-C, or encryption in Nx: every client would need keys, or all bytes would pass through Nx.
- An encrypted disk alone: Nx cannot switch it on. The documents recommend it.

**Open, for the owner (714 and 717), not answered here:** may staff papers be uploaded on a self-host server without a key, or must that be refused? Decision 7 lets it store them in clear; only the deploy log says so.

## Findings

Verified with the release binary of 4.58, **not in the container**, with links like those of Nx:

- **The key alone encrypts nothing.** Without the bucket's default, only a PUT with `x-amz-server-side-encryption: AES256` is encrypted.
- With both, new files are not readable on the disk. Signed PUT with `If-None-Match: *`, its repeat (412), GET, ranges, HEAD, CORS, ETag and speed are as before.
- **Files stored earlier stay readable, and stay in clear**, with the right key, a wrong one or none.
- **Default on, no active key:** every upload and every encrypted file answers 500. After `DELETE ?encryption` uploads work again, in clear. A PUT with the header and no key answers 500 and stores nothing.
- With **another key** old encrypted files answer 500 and new uploads succeed. HEAD still says 200.
- `curl --aws-sigv4` (in the image) can set the default; `weed shell` cannot.
- As root without capabilities, as in Compose, the store **cannot write into a directory of uid 1000 with mode 0755** and ends. `DAC_OVERRIDE` alone is enough.

Verified in source: the image makes `/data` belong to uid 1000, and Compose bypasses the entrypoint that would switch the user. A key that cannot be used is only logged and the store runs on, also `WEED_S3_SSE_KEY` when an old `/etc/s3/sse_kek` lies in the filer. AES-256-CTR does not detect tampering. Names, sizes, types and times stay in clear.

Verified on `master` at a246ed65:

- No test starts `object-storage` from the Compose file; `SeaweedS3Fixture` uses the image's entrypoint and default capabilities.
- Docker kills the store after 10 s; the binary needs about 27 s to stop. Compose stops a replaced container with that container's **old** limit, so a new `stop_grace_period` does not protect the replacement you cause.
- An automatic rollback copies `.env.previous` over `.env` and starts the **new** Compose file. At the first deploy with a key, `.env.previous` has none.
- A secret removed from the GitHub environment arrives empty and overwrites the host's value. `resolve-features.sh` switches a feature off when a key is missing: here, all files.
- `healthy` skips `*-init` services and `up` does not wait for this one: nobody sees it fail.
- These claim encryption at rest without limits: `README.md`, `ARCHITECTURE.md`, `SECURITY.md` (also for PostgreSQL, whose volume nothing encrypts), `docs/pdp-compliance.md` (corrected by 714), the portal's privacy page (717).

Cloudflare's documentation: R2 encrypts everything at rest, with keys Cloudflare manages.

Suspected: on a **new** Compose volume the store never starts, because Docker gives it the image's owner. Decision 0 checks it.

## Decided

0. **First run the real `object-storage` and `object-storage-init` from the Compose file in CI**, on a new volume and on one whose files belong to root. If the new volume fails, add `cap_add: [DAC_OVERRIDE]`, which serves both. Never `user: 1000`: it can lock out existing files. Any other difference is a `blocked` issue.
1. **One new secret, `NX_FILE_STORE_KEY`:** base64 of 32 random bytes, checked in `deploy.yml` like `NX_PAGE_TOKEN_KEY`, different from the other keys. Only `object-storage` receives it, as `WEED_S3_SSE_KEY`; `object-storage-init` gets the S3 credentials and only a flag (`${NX_FILE_STORE_KEY:+1}`).
2. **`object-storage-init` proves first and switches on afterwards**, at every deploy, only with the flag:
   - write a small object of its own with the encryption header; HEAD says `AES256`, GET returns the same bytes;
   - only then set the bucket's default, and prove it again without the header;
   - if the second proof fails and the bucket had no default before this run, remove it again, and uploads go on in clear. An older default stays, because removing it would hide the fault;
   - delete the test objects; no credential on a command line or in a log.
3. **A failed init fails the deploy, with its log and without a rollback.** After the health gate, first `cp .env .env.previous`: a later deploy that fails early puts that file back as the running version. Then wait for the init, with a limit, and exit 1 if it failed.
4. **The store remembers its key.** The first start with a key writes a SHA-256 check value (with a fixed label, never the key) into the data volume. From then on the entrypoint refuses a missing or different key and says what to restore. If the first proof never passed, nothing is encrypted, and the operator may remove the check value by hand.
5. **A deploy never gets that far.** `remote-deploy.sh` compares the key with the check value and refuses before anything is replaced.
6. **A rollback keeps the key:** it is in `.env.previous` before the store is replaced for the first time.
7. **Without a key the volume decides:** with `nx_seaweedfs_data` the server runs on, and every deploy warns that files lie in clear; self-host storage without that volume is refused, also on a server that used R2 until now.
8. **Files stored earlier are not touched.** That would need a backup, a rewrite and a vacuum: another prompt, if the owner wants it.
9. **No key rotation.** If the key is lost for good, encrypted files are gone; after removing the check value by hand, files in clear are served and new ones use a new key.
10. **A gentle stop:** `stop_grace_period` of 60 s for later deploys, **and** `compose stop -t 60 object-storage` right before every `up` that will recreate the running store, also in a rollback.

## Constraints

- The plausible wrong result: the log says "Derived KEK" and the bucket has no default. Only bytes on the disk prove it.
- Never recreate the bucket or the volume; keep the image version.
- `tests/deploy/run.sh` has 2 minutes in CI, and each stop of the store takes about 27 s.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Container tests use the repository's `entrypoint.sh` and init script, not copies, as the Compose services or under their restrictions (read-only root, tmpfs, capabilities):
  - both volumes of decision 0 start and take an upload;
  - earlier files, small and of several megabytes, stay byte-equal, by GET and by range, also after a restart;
  - a new file's marker text is nowhere in `/data`; the same search finds an earlier file's (the control);
  - every case of `AwsS3ObjectUrlPresignerS3CompatTests` and 713's CORS cases pass with and without encryption;
  - a second run changes nothing; a missing bucket is created and encrypted;
  - a store whose key is not active: the init fails and a plain upload still succeeds;
  - with a check value a missing and a different key are refused; without either it serves as today.
- [ ] `remote-deploy.test.sh`:
  - key in use but missing or different: refused, no container touched, `.env` as before;
  - first key on a running server, then a failed gate: the rollback has the key;
  - no key: with the volume deployed and warned; without it refused, on a new and on a running server;
  - failed init: exit 1, reason shown, no rollback; a next deploy whose pull fails leaves the running version in `.env`;
  - `stop -t 60` before each `up` that recreates the store, also in a rollback; none when the store stays;
  - an older version number deploys and keeps the key; R2 is unchanged, with and without a key.
- [ ] `resolve-features.test.sh`: a missing key leaves all other storage values as they are. Each test fails when its part is reverted.
- [ ] `docs/deploy/README.md`, `restore.md`, `secrets-and-variables.md` and `brand-server.md` cover the manual steps of decisions 4 and 9 and:
  - ordered steps for every self-host server: make the key, **keep it in two places outside the server**, set it, deploy (files are away for about a minute), **all before a version with 717**;
  - restoring a copy of the volume needs the key; a copy through S3 is in clear. Nx makes neither;
  - under Rollback: an older `version` may be deployed from a branch that contains this change. Never run Deploy from an older branch or tag, nor start older stack files by hand: without the key, encrypted files and all uploads answer 500 until the current stack files are back.
- [ ] The documents of the findings, but for the privacy page, say what is true:
  - **protects against:** a stolen copy or snapshot of the volume, or a data disk without the system disk;
  - **does not protect against:** a taken server or stolen system disk (`.env` and Docker's files hold the key); the storage key or a signed link in wrong hands; tampering;
  - files from before the switch, and all files of a server without a key, are in clear; object names, sizes and times always;
  - R2 encrypts by itself, with Cloudflare's keys; Nx encrypts single PostgreSQL fields, not the volume.
- [ ] The skill `deploy-and-ci` gets one bullet: the store's key is never changed or dropped, and why the rollback carries it. `python3 .agents/check_instructions.py` reports nothing new.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

`bash deploy/remote-deploy.test.sh`, `bash deploy/resolve-features.test.sh`, `bash tests/deploy/run.sh`; build and test `Nx.Sidecar.Tests` and `Nx.Architecture.Tests`. The PR stays a draft until the container tests pass in CI, and names the run.

## Out of scope

- Encrypting earlier files; key rotation; a backup of the store.
- The privacy page (717 writes it from `docs/pdp-compliance.md`); `docker-compose.dev.yml`; `NX_S3_SSE` and the connectors.
