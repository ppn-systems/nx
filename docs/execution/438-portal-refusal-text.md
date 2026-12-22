# 438 — The admin portal names a refusal instead of a network error

> **Type:** fix
> **Scope:** wasm
> **Depends on:** none
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`

## Findings

- Screens catch with `ScreenErrors.IsTransport(ex, ct)` and show `Error_Network`. That is also what they show for `RequestRejectedException`, an exception that means the opposite: the server answered and said no. `ScreenErrors.ForStatus` already has a text for each status, and `RequestRejectionMapper` in `socket/Nx.Socket` turns the exception into the status.
- With PR #576 a request without the permission is refused at once with such an exception, where it used to time out. An admin whose role was lowered is told to check the network.

## Tasks

1. One place decides the text for a caught exception: a rejection gives the text of its status, anything else that is not the caller's own cancellation gives the network text. Every screen uses it.
2. Check what the portal does beyond the text when a request fails: retry, reconnect, sign-out, a stale grid. A refusal must not start a reconnect or an automatic retry; `Unauthorized` ends where an expired session ends today.
3. Do not store or log the exception message, and never show server text.

## Definition of done

- [ ] Tests: Forbidden, Unauthorized, RateLimited and Unavailable as rejections give their own text; a timeout and a lost connection still give the network text; a cancellation by the caller still shows nothing. The rejection tests fail on master.
- [ ] A guard that no screen maps a caught exception to the network text by itself, if one can be written without matching the text of a single file.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The chat client (prompt 437), the server, new screens.
