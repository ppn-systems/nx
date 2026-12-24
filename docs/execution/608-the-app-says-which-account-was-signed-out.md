# 608 — The app says which account the server signed out

> **Type:** fix (chat app)
> **Scope:** what a user with several organizations sees when the server ends the session of one of them
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Shell/`
> - `ui/Nx.UI.ViewModels/Onboarding/` (only the notice of the choose-server screen, if it needs the organization)
> - `ui/Nx.UI.Core/Localization/`, `ui/Nx.UI.Core/Resources/`
> - `ui/Nx.UI.Components/Views/` (the toast, only if a longer text does not fit)
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/608-the-app-says-which-account-was-signed-out.md`

## Findings

1. Reproduced with two accounts: when the server ends the session of the one on screen, `AppShellViewModel.RemoveScopeAsync` activates the other organization without a word. Somebody who was typing goes on in another organization.
2. By reading: a background account that the server ends only disappears from the rail.
3. `ShowSessionEndedNotice` runs only when no account is left, or for an account that was still loading while the choose-server screen is up.

## Decided

1. When the server ends a session and another account remains, a toast names the organization whose session ended and says to sign in again. The same for a background account. It does not disappear after the usual few seconds when it is about the account that was on screen: that one stays until the user closes it or acts on it.
2. Acting on the toast opens the choose-server screen filled in for that account (server, organization, e-mail), as the app does for a remembered account, if "remember last sign-in" allows it; the other account stays signed in and the screen can be cancelled. If the toast cannot carry an action today without a new mechanism, say so and leave the action out.
3. A sign-out by the user stays silent. An account that is taken over by a newer sign-in of the same account (`_scopes.TryGet` branch) stays silent.
4. Several accounts that end at once (a server restart that revoked them) are all named, not only the last one.
5. The text names the organization only: no member name, e-mail or reason that the server did not send.
6. The desktop case where the window is in the background or in the tray: the toast is there when the user comes back. No system notification.

## Definition of done

- View-model tests through the real shell: shown account ended with another left; background account ended; two at once; the user's own sign-out; the takeover; the last account ended (unchanged screen).
- A headless view test of the toast with a long organization name.

## Constraints

Prompts 601, 603 and 606 are open; 607 and 609 run in parallel and add texts to the same resource files: put new entries next to related ones. A dialog that belongs to the ended workspace must not stay open over the next one: check it, and fix it here if it does.

## Verification

`dotnet test` on `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`; `dotnet build` of `app/Nx.Desktop`.

## Out of scope

- Restoring every stored account at start (next prompt).
