# 352 — migrate-init crashes on startup: give it a writable Nalix config path

> **Type:** fix (deploy, production blocker)
> **Scope:** one compose environment entry plus one architecture test. No code, image, schema or wire change.
> **Depends on:** none
> **Declared paths:**
> - `deploy/docker-compose.yml`
> - `tests/architecture/Nx.Architecture.Tests/HostImageNalixConfigPathTests.cs`

## Context

The first production deploy of image `nx-host:0.0.2` failed. The `migrate-init` service exited with code 139 and the deploy aborted before `host` started.

The owner ran the image on the server and got this output:

```
Unhandled exception. System.IO.IOException: Failed to create directory: /data/config. ERROR: Access to the path '/data' is denied.
   at Nalix.Environment.IO.Directories.ENSURE_DIRECTORY_EXISTS ...
   at Nalix.Environment.Configuration.ConfigurationManager..ctor()
   at Nalix.Hosting.Bootstrap.Initialize()
   at <Module>..cctor()
exit=139
```

`Nalix.Hosting.Bootstrap` runs as a module initializer. In a container it puts its config directory under `/data/config`, which the image user (uid 1654) cannot create, and the unhandled exception in a static constructor crashes the Native AOT process. The `host` service already avoids this with `NALIX_CONFIG_PATH: /tmp/nx-nalix-config` (`deploy/docker-compose.yml`, host `environment`). `migrate-init` uses the same image but has no such entry (`deploy/docker-compose.yml:53-66`).

The coordinator reproduced the fix with the 0.0.2 binary running as uid 1654:
- without `NALIX_CONFIG_PATH`, the process aborts in `<Module>..cctor()`;
- with `NALIX_CONFIG_PATH=/tmp/nx-nalix-config`, it gets past bootstrap and reaches the migration step.

## Tasks

1. `deploy/docker-compose.yml`: in `migrate-init.environment`, add `NALIX_CONFIG_PATH: /tmp/nx-nalix-config`, the same value `host` uses, and a one-line comment saying why: Nalix bootstrap needs a writable config directory and the image user cannot create `/data`. Change nothing else.
2. Add `tests/architecture/Nx.Architecture.Tests/HostImageNalixConfigPathTests.cs` with a `[Fact] EveryServiceRunningTheHostImage_SetsAWritableNalixConfigPath`.
   - Read `deploy/docker-compose.yml` with the helpers the other compose tests use; see `MessengerDeploymentWiringTests.cs` and `DbBackupDeploymentWiringTests.cs` for how they parse services.
   - Find every service whose `image:` starts with `ghcr.io/ppn-systems/nx-host:`.
   - Assert there are at least two (`migrate-init`, `host`).
   - Assert each one sets `NALIX_CONFIG_PATH` to a path under `/tmp/`. `/tmp` is writable for the image user, and a tmpfs where the service is `read_only`.
   - Confirm the test fails on master (without task 1) and passes with it.

## Constraints

- No change to the image, Dockerfiles, application code or Nalix.
- No line-count pins.

## Definition of done

- [ ] `migrate-init` sets `NALIX_CONFIG_PATH: /tmp/nx-nalix-config`.
- [ ] The new architecture test passes, and it fails if the entry is removed from either nx-host service.
- [ ] Nx.Architecture.Tests passes in full; `docker compose -f deploy/docker-compose.yml config` is not required (no Docker), but the YAML must stay valid for the existing compose tests.

## Verification

```bash
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Upstream Nalix changes to its default config location.
- Satellite services, which do not use Nalix hosting.
