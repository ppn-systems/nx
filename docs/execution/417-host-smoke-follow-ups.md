# 417 — Follow-ups of the Host smoke test

> **Type:** ci
> **Scope:** deploy, ci
> **Depends on:** none (PR #540 is merged)
> **Declared paths:**
> - `.github/workflows/ci.yml`: only the image build step of the Host smoke job and its comment
> - `tests/deploy/host-smoke.sh`
> - `.agents/skills/deploy-and-ci/SKILL.md`: only the line on services that run the Host image
> - `docs/deploy/restore.md`: only the typo in step 8

## Findings

- Reported by the review of PR #540: the comment on the build cache of the smoke job describes the `scope=host` entry wrongly. Read every `type=gha` line under `.github/workflows/` and decide whether that entry can ever be hit from this job.
- Verified: `host-smoke.sh` runs Compose under `env -i` and passes on only `PATH`, `HOME`, `DOCKER_HOST` and `DOCKER_CONFIG`. A developer who reaches Docker through `DOCKER_CONTEXT`, or over TLS (`DOCKER_TLS_VERIFY`, `DOCKER_CERT_PATH`), would build with one engine and start the stack on another.
- Verified: the skill says every service on the Host image sets `NALIX_BASE_PATH`, but not that a new such service must be added to `host-smoke.sh`, which is what proves it starts.
- Verified: step 8 of `docs/deploy/restore.md` ends one sentence with "việc xóa.:".

## Tasks

1. Make the cache lines and their comment agree: remove an entry that is never hit, or say truly what it is for.
2. Pass on the three Docker variables when they are set. Nothing else of the caller's environment may reach Compose.
3. Where a new service on the Host image can be found by the script itself from the Compose file, let the script fail when it is not covered; otherwise add the sentence to the skill. Prefer the check.
4. Correct the typo.

## Definition of done

- [ ] The smoke script passes against a real Docker daemon, and fails when one service on the Host image is not covered (if task 3 became a check) or when `NALIX_BASE_PATH` is removed from one of them. The PR gives the output of both.
- [ ] No unset variable becomes an empty one inside Compose.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
bash tests/deploy/host-smoke.sh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

`host-smoke.sh` takes the image as the CI job passes it; read the job for the exact call.

## Out of scope

- What the Host does at start, and any other job of the workflow.
