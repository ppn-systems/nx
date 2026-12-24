# 594: the deploy judges a release by what it does

**Type:** fix (deploy)
**Scope:** the health gate of `deploy/remote-deploy.sh`.
**Depends on:** nothing open. Prompt 595 changes the time limits of the same script; keep to the gate.
**Declared paths:**
- `deploy/deploy-lib.sh`, `deploy/remote-deploy.sh`, `deploy/remote-deploy.test.sh`
- `docs/deploy/README.md`
- `docs/execution/594-the-deploy-gate-judges-the-release.md`

## Findings

1. **A good release is rolled back.** `healthy()` demands `RestartCount = 0` of every service. Docker counts over the life of a container, and postgres, the object storage and the tunnel are not created anew by an ordinary release. One restart by the restart policy weeks ago fails all 24 attempts, the deploy rolls back, and the gate of the rollback fails on the same container.
2. **A broken release passes.** `gate()` returns at the first success, right after `up -d`. A host or connector that ends a few seconds after its start is still "running". The release is reported healthy, there is no rollback, and `.env.previous` now names the broken release.
3. The host has no health check in compose, and nothing looks at its port. `/healthz` of the sidecar is a constant.
4. The output names no service and no reason.

## Decided

- Before `up -d` the script notes container id and restart count of every service of the project. A service fails when it restarted since then. A new container counts from 0. The rollback takes its own notes before its own `up -d`.
- The gate passes when the check holds for 6 probes in a row, 5 seconds apart; a failed probe starts the row again. The 24 attempts become a limit that leaves room for it. The numbers stay settable through the variables that exist, plus one for the row.
- The check also opens the port of the host from the container that already asks the sidecar, with the port from `.env` and its default. A plain connection; no request that the server would log as an error (look at what it logs).
- When the gate fails, the output names each service that failed and why: state, restarts since the deploy, health. No value of `.env` is printed.
- The README says what the gate sees and what it does not: a failure after its window.

## Definition of done

- [ ] In `remote-deploy.test.sh`: an old count that stands still passes, also in the rollback; a count that rises fails; a new container with one restart fails; one that dies at the third probe fails and rolls back, and `.env.previous` keeps the last good release; a host port that does not answer fails; a service that needs 60 seconds passes.
- [ ] The failure output names the service and the reason.
- [ ] The existing cases still say what they said. Each rule fails a test when it is taken out; list the breaks you tried.
- [ ] `shellcheck` is clean as CI runs it.

## Constraints

- Skill `deploy-and-ci`. The scripts run on the owner's server: no new tool there, nothing outside the project is touched, no volume is removed.

## Verification

`bash deploy/remote-deploy.test.sh`, `tests/deploy/run.sh` as far as this environment can, `tests/architecture/Nx.Architecture.Tests`.

## Out of scope

- A health endpoint on the host (D3); the time limit of `compose up`.
