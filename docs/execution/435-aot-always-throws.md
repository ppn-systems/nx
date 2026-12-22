# 435 — An AOT publish fails when the compiler gave up on a method

> **Type:** ci
> **Scope:** ci, deploy
> **Depends on:** none. The branch of PR #576 held a real case; use it only to reproduce
> **Declared paths:**
> - `Directory.Build.targets`, `Directory.Build.props`
> - `.github/workflows/ci.yml`, `.github/workflows/packages.yml`
> - `deploy/docker/*.Dockerfile`
> - `tests/architecture/Nx.Architecture.Tests/**`, `tests/deploy/**`
> - `.agents/skills/csharp-conventions/SKILL.md`, `.agents/skills/deploy-and-ci/SKILL.md`: only the lines about AOT publish

## Findings

- When ILC cannot compile a method, it prints `ILC: Method '…' will always throw because: …`, replaces the body by a throw, and exits `0`. The line is a message, not a warning, so `TreatWarningsAsErrors` does not see it.
- Verified in CI: on commit `27e52354` (run 51105889545) the job `Native AOT publish (Nx.Host)` succeeded with hundreds of such lines, and the binary died at start with `BadImageFormatException`. Only the host smoke test noticed.
- A method that is not on the start path would fail for the first user who reaches it. The satellites have no smoke test at all.
- Verified: the publish logs of all five AOT projects on master `d599ab96` hold no such line, so a rule with zero exceptions is possible.

## Tasks

1. Every AOT publish of the five projects (`Nx.Host`, `Nx.Sidecar`, `Nx.Connector.Zalo`, `Nx.Connector.Messenger`, `Nx.FCM`) fails when ILC reports such a method, and the output names the methods. Prefer one place that also covers the image builds and a local publish (MSBuild) over a check in each workflow. If ILC's output cannot be caught there without fragile overrides of SDK targets, check the log in CI and in the image builds, and say in the PR why.
2. `app/Nx.Desktop` is AOT too: publish it once, report what you find, and include it if it is clean. If it is not, list the methods under Follow-ups.
3. The check must notice when it stops working: a changed wording of ILC or an output that was not captured must not turn it silently green.
4. Do not slow an incremental build that does not publish.

## Definition of done

- [ ] With a temporary method of the kind that broke #576 (not committed), a publish of `Nx.Host` fails and names it; without it, the publish succeeds. Both outputs are in the PR.
- [ ] A publish of each of the five projects succeeds on the branch.
- [ ] A test or a self-check for task 3.
- [ ] No compiler output is hidden that was visible before.

## Verification

```bash
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.FCM/Nx.FCM.csproj -c Release -r linux-x64
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The fix of `FaultRedactingLogger` (PR #576), smoke tests for the satellites, trimming of the mobile heads.
