# 455 — A lost resume reply does not sign the device out

> **Type:** fix
> **Scope:** server
> **Depends on:** nothing (PR #595 is on `master`). Prompt 454 changes the clients' reconnect loops; touch no client here.
> **Declared paths:**
> - `server/Nx.Application/Identity/**`, `server/Nx.Application/DependencyInjection/**`
> - `server/Nx.Domain/Identity/DeviceSessionRecord.cs`
> - `server/Nx.Handlers/Identity/IdentityHandlers.cs`, only if the retry of an unjudged resume needs it
> - `tests/server/Nx.Application.Tests/**`, `tests/server/Nx.Host.Tests/**`, `tests/server/Nx.Infrastructure.Tests/**`

## Findings

Read in the code, not reproduced; start with a failing test.

`SessionResumeFlow.ResumeAsync` replaces token T0 by T1 and answers with T1. When the connection drops before the reply arrives, the client still holds T0:

- Within `DeviceSessionRecord.RotationOverlapWindow` (60 s) T0 is accepted, but the answer carries an **empty** token, so the client keeps T0. It never learns T1.
- At the next reconnect after that window T0 is a retired token. The flow records `TokenReuseDetected`, revokes the session and the member must sign in again, with a theft entry in the audit log for a plain network drop.

## Tasks

1. A resume with T0 inside the window answers with the token that replaced it, so the client can store it. The session is not rotated a second time: a delayed old request must not retire a token the client already has.
2. The server stores only hashes and must keep doing so. The intended way: derive T1 from T0 and the session id with `HmacKeccak256` under a random key that exists only in this process's memory. On an overlap resume derive it again, compare its hash with `session.TokenHash` in constant time, and answer with it only when they are equal. In every other case, for example after a restart of the server or a further rotation, answer with an empty token as today.
3. Say in the PR why the derived token is as hard to guess as a minted one, and what a thief who holds T0 gains inside the window compared with today.

## Constraints

- Nalix cryptography only (`server/` never uses `System.Security.Cryptography`). Clear buffers that hold tokens or keys, as the code around does.
- The key is never stored, logged or configured. No migration and no new environment variable.
- Theft detection stays: a retired token outside the window, or with another device id, ends as it does today. The window keeps its length.
- Every check that applies to a resume today still applies before the token is given out: revoked, expired, disabled member, suspended organization, device id.
- The first token of a sign-in stays random. No packet changes.

## Definition of done

- [ ] A test: rotate, lose the reply, resume with T0 inside the window, then resume with the received token after the window. It succeeds, and it fails on `master`.
- [ ] Two overlap resumes with T0 give the same token, and the stored hash does not change.
- [ ] After a further rotation (T0, T1, T2), T0 gets no token. With another process key the answer is empty.
- [ ] A disabled member, a suspended organization, a revoked session and another device id get no token inside the window.
- [ ] A retired token after the window still revokes the session and writes the audit entry.
- [ ] The retry of an unjudged resume in `IdentityHandlers` still hands the client the token that is valid afterwards.
- [ ] Tests that expected the empty token inside the window state the new rule; no other assertion changes.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal --filter "Category!=Integration"
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- A client that returns only after the window: it is still signed out. Making the window longer is the owner's decision.
- The clients, the portal, the packets.
