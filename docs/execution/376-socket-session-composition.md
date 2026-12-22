# 376 — Split SocketSession into one connection and one client per feature

> **Type:** refactor
> **Scope:** `client`, `app/Nx.Shell`, `wasm`
> **Depends on:** none (runs in parallel with 374 and 375)
> **Declared paths:**
> - `client/Nx.Socket/**`
> - `app/Nx.Shell/**`
> - `wasm/Nx.Web/**`, `wasm/Nx.Web.ViewModels/**`
> - `tests/client/**`, `tests/app/Nx.UI.Tests/**`, `tests/wasm/Nx.Web.Tests/**`, `tests/server/Nx.Host.Tests/**`: callers and fakes of the changed types
> - `tests/architecture/Nx.Architecture.Tests/**`: only files that name a moved type or file
> - `.agents/skills/**`: only lines that describe `SocketSession`

## Context

`SocketSession` is one class in 22 partial files, about 3,450 lines. It owns the encrypted connection and also implements every request of every feature. `ISocketSession` inherits 15 interfaces, so each consumer and each test depends on all of them. The owner approved the split. Project names and top-level folders stay.

## Findings

- Verified: `client/Nx.Socket/Session/SocketSession.cs` holds the connection, the hello negotiation, the retry policy, `RequestAsync`, `SendMutationAsync`, `RequestPooledAsync` and `Subscribe<T>`. The other 21 files only use these helpers plus static `Populate*` and `Copy*` functions.
- Verified: the only shared state is `_isAuthenticated`, set in two places of `SocketSession.Identity.cs` after a successful sign-in.
- Verified: about 20 services in `app/Nx.Shell/Services` take the whole `ISocketSession`, and most use one feature. The portal casts, for example `Session.Client as IOrganizationSettingsSocketClient` in `Settings.razor`, `Units.razor` and `UnitMembers.razor`.
- Verified: `IOmnichannelSocketClient` has 37 members over 8 features, and `IIdentitySocketClient` has 28 over sign-in, members, roles, devices, audit and privacy.
- Verified: 69 test call sites substitute `ISocketSession` and 32 substitute `IIdentitySocketClient`. NSubstitute returns a stable substitute for a property whose type is an interface.
- Suspected: `PushDeviceSocketClient` is already a separate client over the session; use it as the starting pattern.

## Tasks

1. Keep `SocketSession` as the connection only: connect, negotiate, request options and retry, send, subscribe, authentication state, disposal. Move the request plumbing behind one small internal interface that the feature clients receive.
2. Create one `internal sealed` client class per feature, each implementing one public interface, in the existing feature folders. Follow the feature folders of the contracts: Chat (messages with reactions and actions, rooms with management and board, contacts, labels, oversee), Identity (sessions, members, roles, audit, privacy and data subjects, units, settings, push), Omnichannel (accounts with linking, conversations, messages, contacts, friend requests, group participants, tags, quick replies, routing with availability), Storage. Merge very small neighbours when one reason to change covers them.
3. Each `Populate*` and `Copy*` function moves into the client that uses it. One that several clients need goes into one internal mapper per wire type. No copies.
4. `ISocketSession` becomes the connection plus one read-only property per feature client, with no inherited feature interface. The clients are created once per session.
5. Consumers take the narrowest interface they use: `Nx.Shell` services receive the feature clients, not the session, unless they really manage the connection. The portal's casts become properties.
6. Setting the authenticated state goes through one internal member of the connection, called only by the sign-in client.
7. Update tests to the new types. Delete tests that only check forwarding or file names. Keep every test of mapping, retry, idempotency, disposal, key pinning and authentication state.

## Constraints

- `nalix-core`, `csharp-aot`, `avalonia-client`, `admin-portal`, `testing`, `do-not-do`. No wire change, no contract edit, no behaviour change: same opcodes, timeouts, retry mode per call, encryption, exceptions and event order.
- Native AOT and trimming: keep every `DynamicallyAccessedMembers` annotation. No reflection, no service locator, no dictionary of clients by type.
- No allocation per request that did not exist before; the clients live as long as the session. Use after disposal still throws `ObjectDisposedException`. Pooled packets are still returned, and nothing keeps a pooled packet after the callback.
- No compatibility shims: no obsolete forwarding members on `SocketSession`, no second interface with the old shape.
- `Nx.Client.Sessions` stays free of Nalix.
- Plausible wrong results: partial classes under new names; feature clients that call each other; a retry mode lost on a moved call, so a non-idempotent send is retried; one new interface as large as the old one.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `SocketSession` is one file with no feature request in it, and is not partial.
- [ ] No consumer outside session creation and lifecycle code takes `ISocketSession`; the PR lists the ones that still do, with the reason.
- [ ] The PR has a table of every request: old member, new client, retry mode and timeout before and after. A script produced the comparison.
- [ ] Tests cover: retry mode for one idempotent and one non-idempotent call, use after disposal through a feature client, and the authentication state after sign-in, sign-out and reconnect.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Renaming projects or top-level folders, `Nx.Client.Sessions`, view models, any new feature.
