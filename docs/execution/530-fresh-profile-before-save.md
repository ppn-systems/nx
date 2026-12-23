# 530 — A profile saved on one device must not undo a change made on another

> **Type:** fix
> **Scope:** ui
> **Depends on:** #694 (prompt 529)
> **Declared paths:**
> - `docs/execution/530-fresh-profile-before-save.md`
> - `ui/Nx.UI.ViewModels/Workspace/Profile/**`
> - `ui/Nx.UI.Core/Abstractions/IProfileWorkspaceSession.cs`
> - `app/Nx.Shell/Services/Contacts/ProfileSessionService.cs`, `app/Nx.Shell/Services/Session/SocketWorkspaceSession.Management.cs`
> - `ui/Nx.UI.Showcase/ShowcaseWorkspaceSession.Management.cs`
> - `tests/app/**`

## Findings

1. `UpdateOwnProfile` carries the whole profile: name, bio, gender, birthday, phone and both picture ids. `ProfileOwnChanges` fills what the member did not touch from `OwnProfile.Stored`, which is what this device read when the dialog was opened.
2. Nothing tells a second device that the own profile changed. If the member changes the picture on the phone while the dialog stands open on the computer, a save on the computer sends the old picture id and the old name, and the server stores them: the change made on the phone is undone without a word.
3. Once the unused-picture sweep of #694 has deleted the old picture, the same save is refused with `Invalid` instead, and every further attempt sends the same dead id until the dialog is opened again.
4. The merge for this already exists: `ProfileFormValues.Merge(typed, seeded, ProfileFormValues.Of(current))` keeps what the member typed and takes the rest from `current`. Only `current` is old.
5. `ProfileSessionService.GetMemberProfileAsync` also downloads both pictures. A read before each save must not do that.

## Tasks

1. Inside `OwnProfile.ChangeAsync`, under `Order`, read the profile from the server before `send`, store it, and build the change on it. This covers saving the form and uploading a picture or a cover.
2. That read returns the profile without picture bytes. Bytes already held stay while the picture id is the same (`OwnProfile.Store` does this). A picture that changed elsewhere is loaded once, by the reply to the change, which already downloads both.
3. A read that fails or is refused ends the change with that status: nothing is sent, the form stays open, the typed text stays, and the usual notice is shown.
4. A field typed here wins over the same field changed elsewhere. A field not touched here takes the server's value, and the dialog shows it after the save.
5. An account that was signed out or left between the read and the send sends nothing.

## Definition of done

- Tests, each failing when the read is removed: picture changed elsewhere, then name saved here: both stay; cover likewise; name changed elsewhere, then a picture uploaded here: both stay; bio changed elsewhere and name typed here: both stay; the same field changed on both sides: the typed one is stored; an old picture id the server would refuse is never sent.
- Tests: a failing read sends no change and keeps the typed text; an account dropped during the read sends nothing; a save downloads no picture before it is sent.
- The existing tests of the profile dialog pass without being weakened.
- The PR says whether the room edit dialog has the same fault (it sends the room's name, description and picture id together, but rooms get live updates). Report it; do not change it here.

## Constraints

- Skills: `avalonia-client`, `csharp-conventions`, `testing`.
- No change to a packet, to `server/` or to any text. No automatic retry of a refused save.
- The moment between the read and the save stays unprotected; that is accepted. Say so in the PR.

## Verification

Build and test `Nx.UI.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop`.

## Out of scope

- A server push for changes of the own profile.
- Merging two edits of the same text field.
