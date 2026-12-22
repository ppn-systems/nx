# 439 — A failed step in a satellite can be diagnosed and leaves no untracked file

> **Type:** fix
> **Scope:** satellites
> **Depends on:** none
> **Declared paths:**
> - `satellites/**` except `*.csproj` and Dockerfiles
> - `tests/satellites/**`

## Findings

Read from the code.

- `MediaRehoster.RehostAsync` writes the file to the bucket and then inserts its record. When the insert fails, the file stays in the bucket for good: no record names it, so neither retention nor the erasure of a person's data (D17) can ever find it. Every retry adds one more copy.
- The same `catch` logs only the kind of media. A wrong bucket key, a full disk and a database that is down look the same to the operator.
- The satellites hold about forty more `catch` blocks. Some log the exception type, some nothing; nobody has checked which of them hide a failure an operator must know.

## Tasks

1. A failed insert removes the file it had just written, best effort and with a time limit, also when the caller is cancelled meanwhile. An insert whose outcome is unknown (connection lost after the statement was sent) must not lose the file of a record that exists: decide on evidence and say how. Check every other place in the satellites that writes a file before its record.
2. A failure to store media logs the exception type and, for the bucket, the provider's status or error code. Never the message, a key, a URL, an account, a name or a phone number.
3. Go through every `catch` in `satellites/`. Each one either handles an expected case, hands the failure on as a result that is logged, or logs the exception type once. Put the list with the verdict in the PR, and change only the ones that hide a failure. No log line per message of a busy account.
4. `Nx.Satellites.Runtime` is where a rule for all connectors belongs; add nothing twice.

## Definition of done

- [ ] Tests: insert refused → the file is gone; insert with an unknown outcome → no record without its file; removal fails too → the result is unchanged and it is logged; cancellation between the two steps. Each fails on master.
- [ ] A test that a log line of a failed store holds the type and none of the forbidden values.
- [ ] Every changed `catch` has a test.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Also run every test project under `tests/satellites/`; name them in the PR.

## Out of scope

- The server, the client, the provider's refusal reason shown to agents, files that are already orphaned (say in the PR how an operator could find them).
