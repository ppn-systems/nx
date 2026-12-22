# 429 — A failed command does not end the chat client

> **Type:** fix
> **Scope:** app, ui
> **Depends on:** none
> **Declared paths:**
> - `app/Nx.Shell/**` except `Services/Composer`, `app/Nx.Desktop/Program.cs`, the entry points of `app/Nx.Android` and `app/Nx.iOS`
> - `ui/Nx.UI.ViewModels/Shell/**` except `PrivacyGateCoordinator.cs` and the attach and sign-out code of `AppShellViewModel.cs`
> - `ui/Nx.UI.Components/Views/` (the shell view only), `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**`
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`

## Findings

- Verified by reading: neither `app/` nor `ui/` handles an unhandled exception anywhere: no `Dispatcher.UnhandledException`, no `AppDomain` or `TaskScheduler` handler.
- Verified by reading: the view models have about 270 relay commands. The session throws on a timeout, and presumably when the connection is down. Many commands do not catch it.
- Expected from the toolkit, not reproduced: an exception of an async relay command is thrown again on the UI context. There it is unhandled and ends the process, so a request that fails on a weak network would close the app. Reproduce it first with the real dispatcher, and stop with a report if it does not happen.

## Tasks

1. One boundary for the UI thread. A failure that means "the server did not answer or the connection is gone" (timeout, connection, socket) is handled: the app goes on and shows one short localized notice, not one per failure. A cancellation is silent.
2. Any other exception is a defect. Decide from the state the app can be in whether it goes on or ends, and give the reason in the PR. Either way leave a trace of type and stack trace on the device, without the exception message, message text, names or phone numbers, bounded in size.
3. Fatal exceptions are never swallowed.
4. A discarded task (`_ = SomethingAsync()`) that fails is recorded the same way and shows nothing.
5. Go through the commands that change something on the server and list in the PR those that leave the screen wrong when the call throws: a switch showing a value not saved, a dialog closed without saving, a busy indicator that stays. Fix those in the declared paths, list the others under Follow-ups with file and line. The composer is prompt 428.

## Constraints

- No telemetry and nothing sent anywhere. No new package.
- One mechanism for desktop, Android and iOS, trimming-safe.

## Definition of done

- [ ] A headless test runs a real async relay command that throws `TimeoutException`: the dispatcher lives on and one notice is shown. It fails without the change.
- [ ] Tests for a burst of failures, a cancellation, a defect, and the trace holding no message.
- [ ] Every `Verification` command exits `0`; what cannot be run for the mobile heads here is named.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The admin portal, the server, and wrapping every command in its own `try`.
