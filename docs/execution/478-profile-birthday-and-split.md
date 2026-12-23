# 478 — Saving a profile invents no birthday; the profile view model is split

> **Type:** fix
> **Scope:** ui
> **Depends on:** nothing
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/ProfileModalViewModel.cs` and new files under `ui/Nx.UI.ViewModels/Workspace/Profile/` (the view model may move there)
> - `ui/Nx.UI.ViewModels/Shell/**`
> - `ui/Nx.UI.Components/Views/ProfileModalView.axaml(.cs)`, `ui/Nx.UI.Components/Views/WorkspaceView.axaml(.cs)`
> - `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, `ui/Nx.UI.ViewModels/Workspace/Rooms/ActiveRoomViewModel.cs` (usings only)
> - `tests/app/Nx.UI.Tests/**`

Read the `avalonia-client`, `identity-and-privacy` and `csharp-conventions` skills first.

## Findings

Read on `master` at 1c84eaa2, not reproduced.

1. **Invented birthday.** A member without a birthday has 0/0/0, which the server accepts (`IdentityValidationPolicy.IsValidBirthday`) and an avatar upload keeps. The edit form turns it into 1/1/2000 (`EditForm.Of`), shows that in the boxes and sends it: a member who only corrects their name gets a false birthday stored.
2. **Changed birthday.** The save clamps the year to 1950-2020 and the list offers 1950-2015; the server takes 1900-2100. A birthday of 1948 becomes 1950 on any save. A day the month does not have is silently moved.
3. **Data that outlives its account.** `_ownProfiles` keeps name, e-mail, phone, birthday and pictures of every member who was signed in, until the application closes. The dialog's own fields keep the last profile too, and nothing closes the dialog when the active workspace changes or ends. `ForgetFailures` is called from the view for that moment.
4. **Another member's data while loading.** Opening a profile clears the pictures but shows the previous member's name, e-mail and phone until the answer comes; when the read of a colleague fails, they stay.
5. `ProfileModalViewModel` is 733 lines: dialog, edit form, order of own changes, pictures and the two member actions.

## Tasks

1. Tests for 1-4 first; state in the PR which of them fail on `master`.
2. No birthday stays none: the boxes are empty and a save sends 0/0/0. A stored birthday the member did not touch is sent as it is, whatever its year. The list covers every year a living member can have, up to the current one from `TimeProvider`.
3. A birthday chosen in part, or a day the month does not have, is not sent: the form says so and stays open. The member can remove a birthday they stored.
4. When the account of a profile is signed out or its session ends, everything held about it goes and the dialog closes. A switch between two signed-in accounts closes the dialog and shows nothing of the other. The view model or the shell does it, not the view. A call still on its way for the old account changes nothing on screen and brings nothing back.
5. While a profile loads, no data of another member is shown; when the read fails, the dialog says so with an existing text instead of showing somebody else.
6. Split by responsibility, for example the edit form (values, merge, validation) and the ordered own-profile store. Compositional, no partial files, no pass-through members, no interface with one implementation.

## Constraints

- Kept: own changes run one after the other, each built on the stored result of the one before; a field the member did not touch takes what the server holds by now; an open form keeps what was typed when a picture is stored; a failure after closing shows in `LateNotice`.
- No wire, server or stored-data change. No birthday, phone or name in logs.
- New user text in `vi-VN` and `en-US`, short and plain.

## Definition of done

- [ ] Tests: name-only save of a member without a birthday sends 0/0/0; a 1948 birthday survives a name-only save; partial and impossible dates are refused with the text; removing a birthday sends 0/0/0
- [ ] Tests: sign-out, ended session and account switch leave no field and no stored profile of the old account, also with a load, save or upload in flight
- [ ] Test: a colleague whose read fails never shows the previous member's data
- [ ] The existing profile tests pass; an assertion changed because of 1-4 is named in the PR
- [ ] No new file over about 350 lines; the PR lists where each part went
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- The timeline (475), the member list of the admin portal, birthdays already stored wrongly.
