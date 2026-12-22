# 441 — Every satellite image starts, keeps running and stops cleanly in CI

> **Type:** ci
> **Scope:** deploy, fcm
> **Depends on:** none
> **Declared paths:**
> - `tests/deploy/**`
> - `.github/workflows/ci.yml`
> - `satellites/Nx.FCM/Program.cs`
> - `.agents/skills/deploy-and-ci/SKILL.md` (only if a line there becomes wrong)

## Findings

- CI publishes the four satellites as Native AOT but never starts them. Only the Host image is started (`tests/deploy/host-smoke.sh`). A satellite that throws at start, or an image that misses a file, is found on the server.
- `satellites/Nx.FCM/Program.cs` registers SIGTERM without `context.Cancel = true`, unlike both connectors. The runtime then goes on with its default handling and ends the process, so `docker stop` can cut a push in flight and the graceful path after it does not run. Read in the code, not reproduced: prove it first.
- `host-smoke.sh` finds the services on the Host image with a pattern that misses an image reference without a tag or digest.

## Tasks

1. A smoke test for the satellites next to `host-smoke.sh`, with the same isolation (own project name, test values, clean environment, cleanup, no fixed subnet) and shared code instead of a copy. For `sidecar`, `connector-zalo`, `connector-messenger` and `fcm`, on a database migrated by `migrate-init`: the container runs, Docker never restarted it, it still runs after a settle time, and `docker stop` ends it with exit code 0 well inside the grace period. The Sidecar also answers `GET /healthz`. Use dummy values that let a service reach its normal idle state. No service may call a real provider.
2. A satellite added to the compose file without being covered fails the script, as the Host script does for its image. Close the untagged-image gap in both.
3. Run it in CI, required by `CI gate`, only when files that can change the result changed. One matrix leg for each satellite, or whatever is faster. Reuse the build cache and keep the cache small as the Host job does. Do not lengthen the slowest path of CI by more than a few minutes; report the measured times.
4. Fix the stop of `Nx.FCM`. Check the others with the new test and fix nothing else: report what you find.

## Definition of done

- [ ] The CI job is green on the PR, and its log shows each satellite started, stable and stopped with 0.
- [ ] Proof that the job catches both faults, from a CI run or a local run: `Nx.FCM` without the fix, and a service that exits at start. If only CI can run Docker, show it with a temporary commit on this branch and revert it with a normal commit.
- [ ] `CI gate` fails when the new job fails or is cancelled, and passes when it is skipped by the file filter.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
bash tests/deploy/run.sh
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The compose file, the Dockerfiles, deploy workflows, any behaviour of a satellite other than the stop of `Nx.FCM`.
