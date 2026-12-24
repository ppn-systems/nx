# 586 — Names people can recognise: a phone's device name, and the author of a board item who was erased

> **Type:** fix (client)
> **Scope:** the device name a phone signs in with, and the author shown on the room board
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `app/Nx.Shell/Services/Connection/ServerConnectionGateway.cs`
> - `app/Nx.Shell/Platform/`
> - `app/Nx.Shell/Services/Rooms/RoomManagementSessionService.cs`
> - `app/Nx.Android/`
> - `app/Nx.iOS/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/pdp-compliance.md` (only if it names the device name)
> - `docs/execution/586-names-people-can-recognise.md`

## Findings (by reading)

1. `ServerConnectionGateway` signs in with `Environment.MachineName` on every head. On a phone that is the host name, on Android normally `localhost` (platform knowledge, not run on a device). The member's own device list (572) and the administrators' session page then show several equal entries, and the wrong one may be signed out when a phone is lost.
2. The server keeps at most 80 characters of the name (`IdentityValidationPolicy.MaxDeviceNameLength`).
3. Erasing a member blanks `display_name`. Members, messages and poll voters then show `ErasedMemberName`; the author of a board item or reminder (`RoomManagementSessionService.LoadRoomBoardItemsAsync`, and the item the upsert returns) stays blank.

## Decided

- Android: maker and model (`Build.Manufacturer`, `Build.Model`), the maker once when the model already begins with it, first letter upper case. iOS: `UIDevice.CurrentDevice.Model` with the system version. Never `UIDevice.Name`, the Bluetooth name or the account name: they can hold the owner's name. Desktop keeps the machine name.
- A head that gives nothing, or only blanks, falls back to the machine name.
- Sessions that exist keep their name until the next password sign-in. No server change.

## Tasks

1. The head hands its device name to the shell the way the other phone services are handed over (`PhoneFileHandoffHost`, `PushRegistrationHost`), before the shell starts. How the text is put together is plain code in `Nx.Shell` that a test covers; the heads only pass the raw values.
2. The sign-in uses it. It is not logged.
3. A blank author of a board item is shown as `ErasedMemberName`, in the list and in the item an edit returns. Follow how the session already handles a change of language for the other names, or say why the board needs nothing.

## Definition of done

- Tests: maker and model joined; a model that repeats the maker, in another case too; blank values; a name above 80 characters; the desktop name unchanged. The gateway sends the installed name (through the fake socket), and the machine name when none is installed.
- Tests: the board list and the edited item name an erased author; a named author is unchanged.
- The Android and iOS code compiles in CI (Android) or is read line by line (iOS is not built in CI: say so).

## Constraints

- No new permission in the Android manifest, no new entry in the iOS privacy manifest; if one turns out to be needed, stop and say so.
- Static state set by a head must be reset by the tests that set it.

## Verification

- `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`; build `app/Nx.Desktop`.

## Out of scope

- Renaming a device by hand; renaming existing sessions.
