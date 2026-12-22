# 408 — A Host that starts in the production compose stack

> **Type:** fix
> **Scope:** deploy
> **Depends on:** none to start. Prompt 404 changes `db-backup` in the same files; merge `origin/master` once it is merged there
> **Declared paths:**
> - `deploy/docker-compose.yml` (services `host` and `migrate-init`, and a volume if one is needed), `deploy/docker/host.Dockerfile`
> - `tests/deploy/**`
> - `tests/architecture/Nx.Architecture.Tests/HostImageNalixConfigPathTests.cs`
> - `.github/workflows/ci.yml`: only a job or step that runs the new smoke test, and what the CI gate needs for it
> - `docs/deploy/**`: only statements this change makes wrong, and the drill override of 404 once it is on `master`
> - `.agents/skills/deploy-and-ci/**`: only statements this change makes wrong

## Findings

- Reported in issue #535 from a running stack (image built from `master` at `ad043eed`, unchanged `host` service): the container exits while it starts and restarts for ever. `NetworkBanRepository` cannot create `/data/data`, because the image runs as uid 1654 and `/data` does not exist. Reproduce it first.
- Verified: the service sets only `NALIX_CONFIG_PATH`. With `NALIX_DATA_PATH` set to a writable path the Host stayed up (same report).
- Verified: `HostImageNalixConfigPathTests` checks only the presence of `NALIX_CONFIG_PATH`. Prompt 352 fixed the same class of failure for one variable and one service. CI builds no compose stack, so nothing starts the image before a deploy.
- Recorded earlier in `docs/execution/46-*.md`: Nalix derives its directories from `NALIX_BASE_PATH`, by default `/data` in a container.
- Hypothesis: one base path covers every directory Nalix may want (configuration, data, logs, temporary files), which ends this class of failure. Check with the package in use what each directory is and when it is created.

## Tasks

1. Make the Host start in the unchanged production compose file for the image user, with a clean set of volumes and after the container is recreated.
2. Decide from what Nalix writes there whether the data has to survive a recreate. It includes a list of banned addresses, which are personal data: do not keep it in a volume unless losing it weakens a protection that matters, and say in the PR what you found.
3. Add a smoke test that builds the Host image and starts `postgres`, `migrate-init` and `host` from the real compose file with test values. It must show that the Host still runs after its start is complete, that it did not restart, and that it accepts a connection on its port. Run it in CI when files that can break it change. Keep it as cheap as the CI cache allows.
4. Correct the architecture test so that it guards the rule you choose, or delete it if the smoke test covers it.

## Constraints

- No root user, no added capability, no writable mount of the identity volume beyond what exists.
- Test values only; no secret in a log. Mount no production volume name in a way that a local run could damage a real stack: use a separate project name and remove what the test created.
- The Host must still write `host.cert` to the identity volume and find it again after a recreate.

## Definition of done

- [ ] The PR shows the crash before and the running Host after, on the real compose file.
- [ ] The smoke test fails without the fix and passes with it, and its CI run is linked.
- [ ] The public key of the server is the same before and after the container is recreated.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
bash tests/deploy/run.sh
```

```pwsh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The backup service (404), the satellites, and a real deployment.
