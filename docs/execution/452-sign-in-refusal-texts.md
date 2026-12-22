# 452 — The app says why a sign-in did not work

> **Type:** fix
> **Scope:** app, portal
> **Depends on:** nothing (PR #597 is on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Onboarding/**`, `ui/Nx.UI.Core/**`, `ui/Nx.UI.Showcase/ShowcaseServerConnectionGateway.cs`
> - `app/Nx.Shell/Services/Connection/**`
> - `socket/Nx.Socket.Sessions/**`
> - `wasm/Nx.Web.ViewModels/Screens/ChangePasswordScreen.cs`, `wasm/Nx.Web/Resources/Strings*.resx`
> - `tests/app/Nx.UI.Tests/**`, `tests/socket/Nx.Socket.Sessions.Tests/**`, `tests/wasm/**`

## Findings

Read in the code, not reproduced; start with failing tests.

The app has four ways to fail a sign-in and shows "Could not reach the server. Please check the server name or your internet connection" for nearly all of them:

- **Too many attempts.** The server answers `OpStatus.RateLimited`. `SessionLifecycle.SignInAsync` turns `RateLimited`, `Unavailable` and `Fault` into `SessionSignInStatus.ServerBusy` with `IdentityAuthFailure.None`.
- **The app is too old.** `SignInAsync` returns `UpdateRequired`.
- **A request refused before the handler** arrives as `RequestRejectedException`, not as a reply. `SignInAsync` catches it as a transport failure and returns `Unreachable`. `RequestRejectionMapper` can tell the difference.
- `ServerConnectionGateway.SignInWithPasswordAsync` then drops the status: everything that is neither `SignedIn` nor `Rejected`, and every exception, becomes `IdentityAuthFailure.InvalidRequest`. This includes a failure on the device itself, after the server accepted the sign-in (the local store cannot be opened).
- `ConnectionErrorLocalizer.DescribeSignInFailure` maps `RateLimited`, `InvalidRequest` and the rest to the network text.

A member who mistyped the password too often is told to check the internet connection and keeps trying, which keeps the limit active. The portal is right here: `ScreenErrors.ForAuthFailure` has a text for each.

In the portal, the forced password change shows "The data is duplicated or conflicts with existing data." when the server answers `Conflict`. Since PR #597 that answer means the account changed while the password was being saved.

## Tasks

1. Carry the reason from `SessionLifecycle` to the screen without losing it, and give each of these its own text in both languages: too many attempts (wait, then try again), server busy, app must be updated, server not reachable, anything else. "Not reachable" is shown only when the server did not answer.
2. A failure on the device after the server accepted the sign-in must not say that the server is unreachable. Check what remains of that sign-in: the vault entry and the server session. Say in the PR what you found; fix it only if it is small, otherwise name it.
3. A refusal that arrives as an exception is treated like the same status in a reply. Check `AttemptAsync` (resume) for the same confusion: there a refusal that retrying cannot help must still not be mistaken for a rejected token, because that deletes the member's sign-in. If the resume behaviour is right today, leave it and say so.
4. Portal: for `Conflict` on the password change, say that it was not saved because the account has just changed, and to sign in again. Leave `Error_Conflict` as it is for the other screens.

## Constraints

- No text may reveal whether an e-mail address exists. `NotProvisioned` and `InvalidCredentials` stay as they are.
- No server text and no exception message on the screen.
- Do not add a second enum next to `SessionSignInStatus` and `IdentityAuthFailure` that repeats them.
- No contract or server change.

## Definition of done

- [ ] A test per reason, from the transport to the text the screen shows, in the app; each one that is wrong on `master` fails there.
- [ ] A `RATE_LIMITED` refusal and a `RateLimited` reply show the same text.
- [ ] A connection that drops during the sign-in still shows the network text.
- [ ] A test for the portal text on `Conflict`.
- [ ] Both languages have every new text; no unused text is left behind.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/socket/Nx.Socket.Sessions.Tests/Nx.Socket.Sessions.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The workspace screens, the server, the token rotation on resume.
