# 685: deploy to the server of a brand (`sto`)

**Type:** feature (deploy). **Scope:** `deploy.yml`, the scripts it runs, their tests and guides. **Depends on:** nothing. PR 905 also edits `deploy/remote-deploy.test.sh`: whichever is second merges master.

**Declared paths:** `.github/workflows/deploy.yml`, `deploy/remote-deploy.sh`, `deploy/remote-deploy.test.sh`, `deploy/deploy-lib.sh`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/{README,secrets-and-variables,cloudflare-tunnel,brand-server}.md`, `tests/deploy/**`, `tests/architecture/Nx.Architecture.Tests/{DbBackupDeploymentWiringTests,DeployHardeningTests,DeploymentConfigParityTests,OptionalFeatureDeploymentTests}.cs`, this file.

## Findings

- The owner made the GitHub environment `sto` for a separate server that belongs to that customer. `deploy.yml` offers only `staging` and `production`; `remote-deploy.sh:29`, `deploy/backup/check-config.sh:15` and the step "Deploy, health gate and automatic rollback" refuse any other name.
- In those scripts the name decides one thing only: how strict the backup rule is.
- Images hold no brand: the same six images serve every server.
- Nothing stops a deploy with the wrong server address in an environment from replacing another environment's installation: the compose project is always `nx`, and `.env` is upserted key by key, so the database password, tunnel and keys would be overwritten.
- The "Upload stack files" step does not upload `deploy/seaweedfs/entrypoint.sh`, which `docker-compose.yml` mounts. With `NX_SELF_HOST_STORAGE=true` on a fresh server Docker makes a directory there and the storage container cannot start. A customer's own server is where that switch is used.

## Decided

1. `deploy.yml`: `sto` becomes a choice. One place maps the environment to its tier: `staging` is staging, everything else is production. `check-config.sh` and the backup rule of `remote-deploy.sh` go on receiving a tier and do not learn environment names. The next brand must cost one line in the choice list.
2. `remote-deploy.sh` gets the environment name as a fourth, required argument, checked against `^[a-z][a-z0-9-]{0,31}$` here and in the workflow. Before anything changes (before `.env` is touched) it refuses when:
   - `.environment` in the deploy path names another environment;
   - there is no `.environment` but an installation exists (non-empty `.env.previous` or `.env` with an image tag) and the name is neither `staging` nor `production`: installations made before this change belong to those two;
   - a container of the compose project `nx` on this host has another working directory (compose label, both paths resolved with `pwd -P`).
   The message says what was found and that nothing changed, and never prints a value of `.env`. The name is written after all three checks pass. The guide says how to remove the file on purpose.
3. The stack upload includes `seaweedfs/entrypoint.sh`. A test compares every relative bind mount of `docker-compose.yml` with what the step uploads, so the next file cannot be forgotten.
4. The run's title and job summary show the environment and the version. When the host's log of this start holds its public key, the summary shows it: the first person to connect compares it, and the portal can pin it. No key found is not an error.
5. `gh-bootstrap-environments.sh --env` accepts any valid environment name besides `both`.
6. A release goes on deploying staging only. `sto` is always by hand. `deploy-admin.yml` stays as it is: the owner does not want the portal deployed for this environment.
7. `docs/deploy/brand-server.md` (Vietnamese, short): the steps for a new server in order, with a table of what to enter: the seven required keys, the first owner, tunnel, files, connectors, push, backup. It must say:
   - every secret is new for each environment; a missing environment secret silently falls back to a repository secret with the same name, so none of these names may exist at repository level;
   - the app of the brand opens `defaultServerHost` of `brands/<slug>/brand.json`, so the tunnel needs exactly that hostname to `http://host:57300`, and `files.<domain>` to `http://sidecar:8080`;
   - a portal on another domain works only when its origin is in `NX_WS_ALLOWED_ORIGINS`, and app, portal and server must be of the same version because the wire version is compared for equality;
   - the server's identity is new, so moving an existing organization needs its database, files and `nx_host_identity` (link to `restore.md`), not only a DNS change.

## Definition of done

- `remote-deploy.test.sh` covers: a first install writes the name; the same name again passes; another name, an unmarked installation with a new name, and a project in another directory each stop with `.env`, containers and images untouched; an invalid or missing name stops. Each check removed turns a case red.
- Architecture tests cover the tier mapping, the fourth argument and the upload list.
- `actionlint` and `shellcheck` are clean on what changed; `bash deploy/remote-deploy.test.sh` and `tests/deploy/check-config.test.sh` pass.

## Verification

`dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release` and the two shell suites. A real deploy is the owner's; say so in the PR. Never start a workflow.
