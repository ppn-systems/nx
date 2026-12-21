# 344 — List the portal legal-page variables in the environment bootstrap catalog

> **Type:** chore
> **Scope:** `scripts/gh-bootstrap-environments.sh` CATALOG plus one architecture parity test. No production code, no schema, no wire change.
> **Depends on:** 343 (merged)
> **Declared paths:**
> - `scripts/gh-bootstrap-environments.sh`
> - `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`

## Context

Prompt 343 added five optional GitHub Environment variables that `.github/workflows/deploy-admin.yml` passes to `wasm/Nx.Web/deploy/render-legal-pages.sh`: `ADMIN_LEGAL_OPERATOR_NAME`, `ADMIN_LEGAL_OPERATOR_ADDRESS`, `ADMIN_LEGAL_CONTACT_EMAIL`, `ADMIN_LEGAL_EFFECTIVE_DATE` and `ADMIN_LEGAL_BACKUP_RETENTION`. They are documented in `docs/deploy/secrets-and-variables.md:103-107`. The bootstrap script that sets up the `production` and `staging` environments still does not offer them: its CATALOG lists the other portal variables (`ADMIN_PAGES_PROJECT`, `ADMIN_WEBSOCKET_URL`, `ADMIN_SERVER_PUBLIC_KEY` and `ADMIN_ORGANIZATION_SLUG`, around `scripts/gh-bootstrap-environments.sh:86-89`) but not the legal ones. No test catches that gap. `DeploymentConfigParityTests.EnvExample_EveryKeyExceptImageTag_IsInBootstrapCatalog` (`tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs:100-105`) only checks `deploy/.env.example` keys, and the portal variables are not compose keys.

## Tasks

1. `scripts/gh-bootstrap-environments.sh`: add five CATALOG entries right after `ADMIN_ORGANIZATION_SLUG`, keeping the existing `kind|NAME|class` format: `"variable|ADMIN_LEGAL_OPERATOR_NAME|optional"`, `"variable|ADMIN_LEGAL_OPERATOR_ADDRESS|optional"`, `"variable|ADMIN_LEGAL_CONTACT_EMAIL|optional"`, `"variable|ADMIN_LEGAL_EFFECTIVE_DATE|optional"`, `"variable|ADMIN_LEGAL_BACKUP_RETENTION|optional"`. Read the script first. If it has per-entry prompt help or descriptions, add matching one-line English help that names the page and the format (e-mail, `YYYY-MM-DD`). Change nothing else.
2. `tests/architecture/Nx.Architecture.Tests/DeploymentConfigParityTests.cs`: add a `[Fact] AdminDeployWorkflow_EveryVarsAndSecretsKey_IsInBootstrapCatalog`. It reads `.github/workflows/deploy-admin.yml`, collects every `vars.NAME` and `secrets.NAME` reference (reuse the file's existing key-extraction helpers and regexes where they fit), excludes GitHub-provided names such as `GITHUB_TOKEN` if the workflow uses any, asserts that the collected set is non-empty and contains `ADMIN_LEGAL_CONTACT_EMAIL`, and asserts that every name is in the CATALOG (`Keys(CatalogKey(), Read("scripts/gh-bootstrap-environments.sh"))`). If an existing name, such as a Cloudflare credential, is legitimately set some other way and is missing from the CATALOG, add it to a small explicit exclusion set with a one-line reason comment. Do not weaken the assertion.

## Constraints

- Change nothing outside the two declared files. No production code, no workflow change.
- Never abbreviate Organization as "Org". No line-count or exact file-count pins.
- The bootstrap script must keep passing `bash -n` and keep its existing behaviour for every other entry.

## Definition of done

- [ ] The CATALOG lists all five `ADMIN_LEGAL_*` variables as `variable|…|optional`.
- [ ] `AdminDeployWorkflow_EveryVarsAndSecretsKey_IsInBootstrapCatalog` passes, and it fails if any `ADMIN_LEGAL_*` entry is removed (confirm locally by temporarily deleting one line, then restore it).
- [ ] `bash -n scripts/gh-bootstrap-environments.sh` succeeds.
- [ ] Nx.Architecture.Tests passes in full.

## Verification

```bash
bash -n scripts/gh-bootstrap-environments.sh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Any change to `deploy-admin.yml`, `render-legal-pages.sh`, the legal pages or the docs.
- Making any variable required.
