# 440 — A host start does not replace an unchanged trusted-proxy file

> **Type:** fix
> **Scope:** server
> **Depends on:** none
> **Declared paths:**
> - `server/Nx.Host/Configuration/ClientAddressOptions.cs`
> - `tests/server/Nx.Host.Tests/ClientAddressOptionsTests.cs`

## Findings

- CI run 51114266689 (Windows job, attempt 1) failed in `ResumeStormWebSocketIntegrationTests.InitializeAsync`: `UnauthorizedAccessException` from `File.Move(temp, target, overwrite: true)` in `ClientAddressOptions.WriteTrustedProxiesFile`. The pull request it ran for touches only `wasm/`.
- `Startup.BuildHost` replaces `nx_trusted_proxies.txt` in the process-wide Nalix configuration directory at every start, also when the content is the same. The host tests build dozens of hosts in one process, nearly all with an empty list.
- Nalix watches that directory. `ConnectionGuard` re-reads the file 300 ms after a change. On Windows, replacing a file that another handle has open without delete sharing is refused. This is the likely cause, read from the code; it was not reproduced.
- When the move fails, the temporary file stays behind.

## Tasks

1. `WriteTrustedProxiesFile` leaves the file alone when it already holds exactly the content to write. The comparison must not block another reader or writer; a file that cannot be read counts as different.
2. A failed replacement removes its temporary file and still throws: a host must never start with a trusted-proxy list other than the configured one.
3. Do not swallow the failure and do not weaken the replacement: it stays atomic. If you find that a changed list can still collide with Nalix's reader on Windows, allow a short, bounded retry for the sharing failure only, and say in the PR why.

## Definition of done

- [ ] A test: an unchanged list leaves the file untouched (for example its last write time set to an old value stays). It fails without the change.
- [ ] A test: a changed list, and a list changed to empty, replace the content.
- [ ] A test: a replacement that fails throws and leaves no temporary file (for example a directory at the target path).
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --filter "Category!=Integration" --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Nalix watcher, the host test fixtures, the meaning of `NX_TRUSTED_PROXIES`.
