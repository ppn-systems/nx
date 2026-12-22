# 405 — Use Zalo.Net 1.1.1

> **Type:** fix
> **Scope:** satellites
> **Depends on:** none (393, PR #518, changes the runtime of the same connector; merge `master` before the final push)
> **Declared paths:**
> - `Directory.Packages.props`: only the version of `Zalo.Net`
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloMessageSender.cs`: only comments
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`: only a new test for the resend behaviour, if task 3 finds a place for it

## Findings

- Verified: in `Zalo.Net` 1.1.0 `ZaloHttpClient` sent a failed POST again to the next host, also when the first host had already taken the request. A customer could get the same text several times, below the at-most-once rule of the connector.
- Verified: 1.1.1 is on NuGet.org. A request other than GET goes to the next host only when no connection was made (name resolution, connect, TLS, proxy tunnel). Every other failure goes back to the caller after one attempt. Reads keep the full failover. Apart from dependency updates nothing else changed.
- Verified: the comment on `DefaultCallTimeout` says the 30 s deadline keeps the host failover from sending again. It did not: the failover also ran on a dropped connection or an error status within the deadline.
- Hypothesis: with 1.1.1 a call that failed before reaching any host, or got an HTTP error status, surfaces as another exception type or status than before, and the sender's error mapping treats it differently.

## Tasks

1. Raise the version. Check that restore takes the package from NuGet.org.
2. Correct the comments of the sender: what the connector guarantees itself, what the library guarantees since 1.1.1, and why the deadline is 30 s.
3. Follow each exception that `ZaloHttpClient` can now return through the sender's mapping. "Outcome unknown" must stay "never retried". If a mapping is wrong, open a `blocked` issue with the case; do not change it silently.

## Constraints

- No change of the send behaviour of the connector itself in this prompt.
- No request to a real Zalo server from a test. No phone number, name or message text in logs.

## Definition of done

- [ ] The PR lists each failure (no connection, connection dropped after sending, timeout, HTTP error status) with the exception the library returns and the state the outbound job gets.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

If the publish cannot link here, CI runs it and the PR says so.

## Out of scope

- Changes in the `Zalo.Net` repository, and the runtime and lease code of 393.
