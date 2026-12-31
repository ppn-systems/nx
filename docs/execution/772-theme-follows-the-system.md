# 772 — The app follows the system's light or dark setting unless somebody chose

> **Type:** fix
> **Scope:** `ui/settings`, `app/shell`
> **Depends on:** none. 761, 762, 764 and 765 run in parallel; 762 also edits `AppShellViewModel.cs`: keep your change there to the one default
> **Declared paths:**
> - `ui/Nx.UI.Core/Models/UserPreferences.cs`, `ui/Nx.UI.Core/Platform/ThemePreference.cs`
> - `ui/Nx.UI.Storage/Preferences/`
> - `ui/Nx.UI.ViewModels/Settings/`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs` (the default), `ui/Nx.UI.ViewModels/Shell/ShellPreferencesApplier.cs`
> - `app/Nx.Shell/ShellApplication.cs`, `app/Nx.Android/MainActivity.cs` (only if the system's change does not arrive)
> - `tests/app/`

## Context

The owner on 2026-12-31: the app is black on their machine; the default should be white or follow the system. Decision of the coordinator: follow the system. The admin portal already does.

## Findings (master 7c3ff064)

- The default is `ThemePreference.Dark` in three places: `UserPreferences.cs:43`, `SettingsViewModel.cs:250`, `AppShellViewModel.cs:282`.
- The whole record is saved on any change, also when a sign-in remembers the server and address. So nearly every installed app has `Dark` in its file though nobody chose it. A new default alone changes nothing for them.
- `ShellApplication.OnFrameworkInitializationCompleted` applies the default first and the stored preferences after an asynchronous load. With the new default, somebody who chose dark on a light system could see a light frame at every start.
- `ThemePreference.System` maps to `ThemeVariant.Default`, which follows the platform.

## Tasks

1. The default is `System` in all three places.
2. A stored `Dark` from a file written before this change cannot be told from a choice: it becomes `System` once. A stored `Light` or `System` stays. From then on the file says that the value is chosen, so a `Dark` picked afterwards stays, also after a restart, after an unrelated setting is saved, and after a sign-in. An older app that reads the new file must not fail.
3. A start shows no frame in the wrong theme when the member chose light or dark: the stored theme is known before the window or view is first painted. Read only what is needed and keep a missing, damaged or locked file harmless (then: system). Do not delay the start by waiting for the network or the database.
4. When the system changes between light and dark while the app runs and the choice is `System`, the app follows without a restart: on the desktop, and on Android and iOS as far as the code shows (for Android check which configuration changes the activity handles). Say in the PR what could not be tried here.
5. Look at both themes once on the first screens a new member meets (choose server, sign-in, inbox, settings), on a desktop and a phone size. A place that reads badly in light is fixed only if it is inside the declared paths; otherwise report it.

## Definition of done

- Tests: no file gives System; an old file with Dark gives System and keeps every other setting; an old file with Light stays light; Dark chosen now survives a restart, another setting saved and a sign-in; a damaged file gives System; the theme is applied before the first frame; a system change is followed with System and ignored with a choice. Each fails without the change.
- Tests that relied on the dark default set their theme themselves.
- Pictures of the four screens in light and dark, with invented data.
- UI and architecture tests pass. A draft pull request with green `CI gate`.
