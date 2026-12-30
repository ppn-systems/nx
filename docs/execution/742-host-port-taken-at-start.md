# 742 — The Host's port must not be taken before it listens

> **Type:** fix
> **Scope:** `deploy/`, the smoke test of the Host
> **Depends on:** nothing. In parallel: 727 (`ci.yml`, CI guard tests, `deploy-and-ci` skill), 740 (Windows scripts), 741 (Nalix 14.4.6: packages, `server/`, `socket/`), 733 (portal). No shared file. Never at the same time as 720.
> **Declared paths:**
> - `deploy/docker-compose.yml`, `deploy/docker-compose.dev.yml` (only if it runs the Host)
> - `deploy/remote-deploy.sh`, `deploy/deploy-lib.sh`, `deploy/remote-deploy.test.sh`
> - `tests/deploy/host-smoke.sh`, `tests/deploy/smoke-lib.sh`
> - `docs/deploy/README.md`, `docs/deploy/secrets-and-variables.md` (only where they describe `NX_WS_PORT` or a failed deploy)

## Context

A deploy failed in CI because the Host ended with an exception in its first second. Docker started it again and the second start worked, but the health gate rightly counts a restart as a failure, so on a real server the new version would have been rolled back (or, on an empty machine, reported as failed) for no visible reason. The owner deploys by himself and would meet this without a clue.

## Findings

Verified on `921649f9`:

- `master` run 52806352070, attempt 1, job 163456610267 (`Host smoke test (compose)`), step of the real `remote-deploy.sh`: `host: state=running restarts since the deploy=1`, then `FAIL the first deploy on an empty machine failed`. The commit (prompt 729) changes no server, image or deploy file.
- The end of the first start's stack trace is in the log: `NetworkApplication.ActivateAsync` ← `RunAsync` ← `Program.RunRuntimeAsync` ← `PostgresHost.RunAsync`. In Nalix 14.4.5 what throws there is the start of the dispatcher or of a listener. **The exception itself is not in the log**: the script prints the last 50 lines and the smoke test the last 80, and the second start's lines pushed it out.
- The Host listens on `NX_WS_PORT`, 57300 by default. Linux gives outgoing connections a local port from 32768 to 60999 unless told otherwise. The Host opens connections to PostgreSQL before it listens.

Suspected, not proven: one of those connections had been given port 57300, so the listener found its address in use. Each start draws a handful of ports out of 28,232, so this would hit very few starts, which fits one failure among many green runs.

## Decided

1. In the compose file the Host's container reserves its own port: `sysctls: net.ipv4.ip_local_reserved_ports: "${NX_WS_PORT:-57300}"`. The kernel then never gives it to an outgoing connection, while binding it explicitly still works. The setting belongs to the container's network namespace and needs no capability. The port number stays 57300: installed apps, tunnels and documents name it.
2. A failed deploy shows why: when a service was restarted since the deploy, the log of its **earlier** start is printed so that the first exception can be read, not only the end of the last start. Bounded output; no environment, no secret.

## Tasks

1. Prove or refute the suspicion first, without Docker: in a network namespace of its own (`unshare -rn`, loopback up, `ip_local_port_range` narrowed to a few ports around the test port), a small program holds an outgoing connection whose local port is the test port and then opens the kind of listener Nalix opens (`TcpListenerBase`: dual-stack wildcard socket). Record the exact exception; then the same with `ip_local_reserved_ports` set. Put both results into the PR. If the listener opens nevertheless, stop and open a `blocked` issue with what you saw: the cause is then another one and Decided 1 is not to be shipped as its repair.
2. Decided 1. Check that the deploy scripts, `compose config` and the smoke tests accept it, also with `NX_WS_PORT` set to another port.
3. Decided 2 in `remote-deploy.sh` and in `smoke-lib.sh`, with a case in `deploy/remote-deploy.test.sh`: a service that restarted, whose first start wrote an exception followed by more lines than the script prints today.
4. `host-smoke.sh` asserts inside the running Host container that its port is in `/proc/sys/net/ipv4/ip_local_reserved_ports`. If the image has no shell, read it from another container that shares the network namespace.
5. One sentence in the document that describes a failed deploy, in Vietnamese, if the output changes for the owner.

## Constraints

- The health gate stays as strict as it is: a restart since the deploy is a failure. No retry, no longer wait.
- `cap_drop`, `no-new-privileges` and every other setting of the service stay.
- Do not publish a port and do not change the network of the stack.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The PR shows the exception with the port taken, and a listener that opens, or a port that is never given out, with it reserved.
- [ ] `host-smoke.sh` fails when the `sysctls` entry is removed.
- [ ] The new case of `remote-deploy.test.sh` fails with the old script.
- [ ] `Host smoke test (compose)`, `Test (satellites)` and `CI gate` are green on the head.
- [ ] The PR says that the failed run itself did not record its exception, so that the cause of that one run stays a conclusion.

## Verification

```bash
bash deploy/remote-deploy.test.sh
bash tests/deploy/run.sh
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

`host-smoke.sh` needs Docker: CI runs it.

## Out of scope

- Another port number, a retry of the bind inside the Host, Nalix itself.
- The other services: none listens inside that range.
