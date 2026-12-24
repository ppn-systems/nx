# 567 — The first real deploy fails: the tunnel's address is taken, and a pasted line break refuses the portal's e-mail

> **Type:** fix (deploy)
> **Scope:** the pinned address of `cloudflared`; white space around the `ADMIN_LEGAL_*` values
> **Depends on:** nothing. Prompts 561 and 565 (PR 734) run at the same time and touch none of these files.
> **Declared paths:**
> - `deploy/docker-compose.yml`
> - `wasm/Nx.Web/deploy/render-legal-pages.sh`
> - `.github/workflows/ci.yml` (only if the new check cannot run in the existing Host smoke job without it)
> - `tests/deploy/`
> - `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/DeploymentLayoutTests.cs`
> - `tests/wasm/Nx.Web.Tests/LegalPagesTests.cs`
> - `docs/deploy/cloudflare-tunnel.md`
> - `docs/deploy/secrets-and-variables.md`
> - `docs/deploy/admin-portal.md`
> - `docs/execution/567-deploy-tunnel-address-and-legal-email.md`

## Findings (master c6f592d5)

1. The owner's deploy of 0.0.3 stops at `Container nx-cloudflared-1 Starting` with `failed to set up container networking: Address already in use`. Host and sidecar had started.
2. `docker-compose.yml` pins `cloudflared` to `172.30.77.2` in `172.30.77.0/24` with no range set aside for the other containers. Docker gives those the lowest free address, the gateway takes `.1`, and `cloudflared` starts last (`depends_on` host and sidecar). So the first container of the network, PostgreSQL, always takes `.2`, and every deploy with a tunnel fails. No smoke test sees it: `tests/deploy/smoke-lib.sh` resets the network and never starts the tunnel profile.
3. Reproduced by the coordinator on Docker 29.10.1 and Compose 5.8.1 with the same network and `busybox` in place of each image: the same error, with `postgres` on `.2`. With `172.30.77.250` instead, on the network that already existed, `up -d` succeeded, the network was not recreated, PostgreSQL was not restarted, and three more deploys that recreated host, sidecar and `cloudflared` succeeded.
4. `NX_TRUSTED_PROXIES` has the same address as its default (`:165`). The two must change together: otherwise the Host refuses every connection through the tunnel.
5. The portal deploy fails with `ADMIN_LEGAL_CONTACT_EMAIL is invalid`. In the logs of the two failed runs the address is well formed and is followed by a line break, which `render-legal-pages.sh:76` rejects through `has_control`. A value pasted into a GitHub variable easily gets one, and the message does not say so.

## Tasks

1. Pin `cloudflared` to `172.30.77.250` and change the default of `NX_TRUSTED_PROXIES` and every comment and document that names the old address. Leave subnet and `ipam` as they are: a changed network definition makes Compose recreate the network, and with it PostgreSQL. A comment at the address says why it is high.
2. The document tells an operator who set `NX_TRUSTED_PROXIES` by hand to the old address to clear or change it.
3. A check that needs Docker and runs in CI: the services of the real `docker-compose.yml`, on its own network definition, come up in their order with `cloudflared` last, the image and command of `cloudflared` replaced by a stand-in; then `cloudflared` has its address and the others do not. Run `up` a second time with changed host and sidecar, and it still holds. It must fail with `.2`. Reuse the Host smoke job and its image where that is cheap; keep the run short.
4. A guard without Docker: the default of `NX_TRUSTED_PROXIES` is the pinned address.
5. `render-legal-pages.sh`: remove white space, line breaks included, at both ends of each of the five values before any check; a value that is empty after that counts as unset. A control character inside a value stays refused, and an e-mail refused for one says so without printing the value.

## Definition of done

- [ ] The check of task 3 passes, and fails with the old address (shown in the PR).
- [ ] `LegalPagesTests`: an e-mail, a date and a name with a trailing line break (LF and CRLF) and spaces render as the clean value; only white space gives the fallback and its warning; `a@example.test` + LF + a second address is refused; the value is never echoed.
- [ ] The guard of task 4 fails when one of the two addresses changes alone.
- [ ] No file but `docs/execution/` names `172.30.77.2` as the address of the tunnel (test data of `ClientAddressOptionsTests` may stay).

## Constraints

- D3 and D8: no published port, no new service.
- The plausible wrong fixes: giving PostgreSQL a fixed address too, dropping the pinned address and trusting the whole subnet (any container could then forge a client address), `ip_range` (recreates the network), and telling the operator to run `docker compose down`.

## Verification

`tests/deploy/run.sh`, the new check if Docker runs here (`dockerd` is installed; if it does not start, say so), `Nx.Architecture.Tests`, `Nx.Web.Tests`.

## Out of scope

Any other deploy variable; the server and the clients.
