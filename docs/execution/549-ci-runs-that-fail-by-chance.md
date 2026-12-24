# 549 — Three ways a CI run fails by chance

> **Type:** test (CI and test code only)
> **Scope:** the Linux test jobs and two tests of `Nx.UI.Tests`
> **Depends on:** nothing
> **Declared paths:**
> - `.github/workflows/ci.yml`
> - `tests/deploy/` (a new script, and its test if it has logic worth one)
> - `tests/app/Nx.UI.Tests/Contacts/MemberDirectoryServiceTests.cs`
> - `tests/app/Nx.UI.Tests/Fixtures/`
> - `tests/architecture/Nx.Architecture.Tests/` (only a test that ties the image list to its sources, if you choose one)
> - `.agents/skills/deploy-and-ci/SKILL.md` (only if a rule there becomes wrong or a new one is needed)
> - `docs/execution/549-ci-runs-that-fail-by-chance.md`

## Findings (master 89794fd0)

1. **Docker Hub.** Twice on 2026-12-24 a test job failed whole because the first image pull was refused: `failed to resolve reference "docker.io/testcontainers/ryuk:0.14.0": failed to fetch oauth token: ... auth.docker.io/token: 403 Forbidden` (job 159130180245: 80 tests of `Nx.Host.Tests` failed in one second). A re-run passed the other time. Testcontainers pulls when the first test needs an image and does not try again. The jobs `Test (app)`, `Test (host)` and `Test (satellites)` use `postgres:17-alpine`, `chrislusf/seaweedfs:4.58` and the reaper image of the Testcontainers package; `PostgresErasureReplayIntegrationTests` builds one from a Dockerfile.
2. **`MemberDirectoryServiceTests.ResolveNames_AfterBrowsingManyNames_StillHasALookupForAnAssigneeWithoutOne`** failed on master (job 158970984874: expected 8 calls, got 9). Verified by reading: the first `GetMemberNamesAsync` returns when the listing is merged, while the lookups that listing started (`MemberDirectoryService.FetchAsync` sets `_lookups`) still run in the background. The names given to `Learn` can reach that older loop, whose call is then counted with those of the refresh. The service is right; the test does not wait for `IdleAsync` before it goes on.
3. **`HeadlessStrangerBannerViewTests.OpeningAChatWithAStranger_ShowsTheBanner`** failed on master (job 158920514765) after 1 ms with "The calling thread cannot access this object because a different thread owns it", thrown inside `HeadlessUnitTestSession.EnsureIsolatedApplication` → `AvaloniaHeadlessPlatform.Initialize` → `DefaultRenderLoop.Add`. Suspected, confirm first: the session sets the application up again for each dispatch, and a test of another collection that runs at the same moment touches `Dispatcher.UIThread` (directly, or by creating an Avalonia object) in the gap, so that the dispatcher belongs to its thread.

## Tasks

1. Pull the images the job needs before its tests, each with several tries and a growing pause, and fail with a clear message when all tries fail. Only the jobs that use Docker, and each only its own images. An image that is already present is not pulled again by Testcontainers (check its default pull policy). A list that falls behind must do no harm: Testcontainers pulls the missing one as today. Say how the reaper's version is kept right.
2. Make the test of finding 2 wait for the first requests, and look for the same omission in the other tests of that class that count calls.
3. Reproduce finding 3 or prove its mechanism from the Avalonia 12.1.6 sources or assemblies, then remove the cause for every headless test, not for this one alone. Prefer one application for the whole test assembly if Avalonia offers that isolation and the tests stand it; otherwise keep other collections from touching the dispatcher, with a guard. Do not hide it with a retry, and do not turn off parallel tests for the whole project without measuring the time it costs and saying it.

## Definition of done

- [ ] A refused first pull no longer fails a job; shown by a run of the script with a `docker` stand-in that fails twice and then succeeds, and one that always fails.
- [ ] The race of finding 2 is shown (for example with a held profile answer) and gone.
- [ ] The cause of finding 3 is named with evidence, and gone; `Nx.UI.Tests` passes at least 10 times in a row.
- [ ] The time of `Nx.UI.Tests` before and after is in the PR text.
- [ ] No test is skipped, disabled, loosened or retried.

## Constraints

- No production code. No credential for Docker Hub and no new secret. No third-party action that is not used in the repository today.
- If finding 3 turns out to need more than the declared paths, name the files in a `blocked` issue and deliver the other two.

## Verification

`Nx.UI.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says. CI on the PR runs the changed workflow.

## Out of scope

The Docker builds of the smoke jobs, which take their base images from another registry.
