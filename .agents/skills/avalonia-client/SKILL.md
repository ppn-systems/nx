---
name: avalonia-client
description: >-
  Rules for the Nx Avalonia chat client (desktop, Android, iOS): where a client
  feature is wired from socket client to view, localization strings, Vietnamese
  IME in the composer, the message list, choose-server and key pinning, local
  storage and secrets, sign-out behaviour, headless UI tests, mobile heads. Use
  for any change under ui/, app/ or socket/Nx.Socket.Sessions, when adding
  user-visible text, or when a headless, localization or client guard test
  fails. Not for the admin portal under wasm/.
---

# Avalonia client

Owner decisions that apply: D2, D11, D17.

## A client feature, end to end

A feature that talks to the server passes through these, and the build breaks if one is missing:

1. The contract packet and the `I<Feature>SocketClient` with its implementation in `socket/Nx.Socket` (see `wire-and-handlers`).
2. A session service in `app/Nx.Shell/Services/<Feature>` that implements the port of step 3. What the feature pushes is an event of that port, raised by the service.
3. An `I*WorkspaceSession` port in `ui/Nx.UI.Core`. `IWorkspaceSession` hands it out as a property that is never null: it does not inherit the port and `SocketWorkspaceSession` forwards nothing. What the service needs from the session it gets in its constructor. View models see only these interfaces, never packets or the socket, and one that needs a single port takes the port, not the session. The interfaces `IWorkspaceSession` inherits hold only what the session itself decides (the kind of a room, the merge of two sources, the connection, the sign-in, the local data); a member that only passes a call to one service belongs on a handed-out port. Nothing asks a session, or a port of one, what it is (`SessionPortCastGuardTests`).
4. **The test double `FakeWorkspaceSession` in `tests/app/Nx.UI.Tests/Fixtures/FakeWorkspace`** hands out its own implementation of the port, a private class nested in the fake; while no test reaches a member, it throws `NotSupportedException`. The folder is near the limit of `FolderSizeTests`: put the double of a new port in the file of a related one. A substituted session comes from `TestSessions.Substitute()`, which substitutes a handed-out port by itself: set up and assert on the port (`session.Polls.Received(1)`, never `session.Received(1).Polls`), and clear its calls on the port too, because `session.ClearReceivedCalls()` leaves them.
5. View model in `ui/Nx.UI.ViewModels`, view in `ui/Nx.UI.Components`.
6. Strings (below).

`LayerDependencyTests` pins which client project may reference which; view models never name a storage implementation. The application is composed by hand in `app/Nx.Shell` (no reflection, no service locator); platform heads set their platform services on the static hosts before the shell starts. The palette is installed for the whole application by `ClientTheme` in `app/Nx.Shell/Theme`. Views take every colour and corner radius from the keys of `ThemeResources.axaml`: a colour that must stay fixed is listed with its reason in `ClientColorGuardTests`, and a colour drawn on a new surface adds its pair to `ThemeContrastTests`. The app keeps its own blue palette; the n12d look belongs to the admin portal only (owner, 2026-12-23).

## Dialogs

A dialog with a title row and a close button is a `DialogFrame` (`ui/Nx.UI.Components/Controls`), not a scrim and card written again: it takes `Title`, `Close`, `CloseName`, `CardMaxWidth`, `CloseOnTapBeside`, the content and `Footer`. `Title` is the words, or a control where something stands beside them; give its `TextBlock` no font of its own, it takes that of the title row. `DialogBehavior.Confirm` goes on the part of the content that holds the inputs. Its scrim is a template part, so a test that looks for dialogs walks the visual tree too (`Tree.Below`). Older dialogs that draw their own still use `DialogBehavior` directly.

## Strings

- Add every key to both `ui/Nx.UI.Core/Resources/Strings.resx` (Vietnamese, the default) and `Strings.en.resx`, with the same placeholders. `LocalizationResxTests` checks parity.
- The build writes a property of `LocalizationService` for every key (`ui/Nx.UI.Core/LocalizationStrings.targets`): bind to it from AXAML and write no property by hand. Only a property that formats is hand-written in `LocalizationService.cs` and removed in the targets file.
- `Get` and `Format` take the key as a string, and a missing key shows the key. So no key is written as a string under `ui/` and `app/` (`LocalizationKeyGuardTests`): write `nameof(LocalizationService.<Key>)`, in a table of keys too, or read the property where the text is only read. A composed key (`$"…"`) needs a test that walks every value it can take, named in `s_walked` of `LocalizationKeyGuardTests`, and its properties an entry in `DeadMemberAllowList`, or the dead-member guard reports them. Tests may write an expected key as a string.
- No Vietnamese or English literal in `.axaml` or view-model code.
- User-facing text contains no technical words (Nalix, WebSocket, TOFU, key algorithm names and the like). A test enforces the word list.

## Phone layout

- In the chat screen a compact control has a hit area of at least 44 by 44 and no text is under 12 (messages and the input are 16 with a line of 22). The desktop sizes are smaller. Give both as styles, the compact one under `.compact`: a value written on the control itself beats every style, and a `UserControl` subclass is matched by `:is(UserControl).compact`, not `UserControl.compact`. `PhoneChatHeadlessTests` checks the chat screen.

## Vietnamese input

Typing Vietnamese with Telex or VNI is a first-class requirement (D11), and the composer's keyboard and focus handling exists because of real bugs. Read [reference/vietnamese-ime.md](reference/vietnamese-ime.md) before changing the composer, its send button, focus handling or anything that writes the composer text.

## Message list

- The list is chronological and virtualized; it is never flipped upside down. An optimistic item is replaced in place, never removed and re-added. A history page is inserted as one range.
- What an incoming and an outgoing bubble hold is `MessageBubbleContentView`: a new kind of content goes there, never into a row. The rows keep the bubble itself, the sender's header, the avatar, the ticks and the slot of the actions. A colour that differs by side is a style under its `mine` class.
- New messages never scroll the list when the user has scrolled up; a floating counter appears instead.
- Media is keyed by object id, never by its presigned URL, and cached encrypted. Only Nx objects render as images. Links open only for `http`, `https` and `mailto`. The client fetches no link previews.
- A row of any list needs its own name, or a screen reader says the item's `ToString()`: bind `AutomationProperties.Name` on the template root to an existing text and set `AccessibilityView="Raw"` on the child that shows it. A combo box over items that are not text is a `LabelledComboBox`.
- No push says that a disappearing message ended. The timeline's one sweep (`MessageTimelineViewModel.DropEnded`) takes ended rows out; a new surface that keeps message text or files joins it.
- An internal note and a reply to a customer must differ in colour and label. A quick reply expands into the composer; it is never sent automatically.
- A narrow layout opens `MessageActionSheetView` (hosted by the workspace) where a wide one opens the flyout of `MessageActionsBar`. Below reply and share both show `MessageEntryViewModel.BuildMenuActions()` through `MessageMenuItemView`: a new action of a message goes into that list and its kind, never into a view. The list is built when a menu opens, never for a row that scrolls by. In the message list `RowListBox` closes every menu of a row that is given back, so a menu never acts on another message; this includes a row replaced by a newer view model of the same message (pinned, read). The details panel sets its narrow sizes under the `touch` class of `ConversationDetailsView`; a view that another screen also shows keeps both its base and narrow sizes in its own styles.

## Choosing a server and trusting its key (D2)

- TOFU is enabled in one place only: `ServerProbeClient` in `socket/Nx.Socket`. Every normal session is created with the pinned key and `AllowTofu = false` set explicitly, because the Nalix default is `true`. Do not build transport options by hand.
- A key mismatch is a hard stop with no override. A deep link, QR code or prefilled address is never trust.
- Server addresses go through `ServerEndpointNormalizer`.

## Phone and narrow window

- `Navigation.IsCompactLayout` says the window is narrow, never that the device is a phone. What only a computer has (autostart, the sound, keyboard shortcuts) hides on `SettingsViewModel.IsPhone`, which only the single-view branch of `ShellApplication` sets.
- Phone sizes are opt-in classes under `.phone` in `ControlStyles.axaml` (`tap`, `primary`, `secondary`, `field`, the text roles). A local attribute on the control beats them. `ControlStyles.axaml` is loaded by the client only, so a headless test that measures sizes adds it to its window.
- The lock screen, the two rail menus and the settings menu of a phone run `AskSignOutCommand` before signing out. The closed-account, required-password and privacy-notice screens sign out without that question.

## Preferences

- A preference is a property of `UserPreferences`. Every write goes through `PreferencesKeeper`, as a change of the one thing (`Update(p => p with { ... })`); never build a `UserPreferences` from what a screen holds, or what the screen does not know is reset. A change made before the load is laid over the file.
- An absent field keeps its meaning of today; only a file that is there and cannot be read or parsed gets the closed values. The source-generated reader gives an absent property `default`, not its initializer: choose a new property's name so that `false` or empty is what a file without it should mean (`HideMessageInNotification`, where that is the text shown). A new property also needs its value in the list of `PreferencesKeeperTests`.
- The closed values are the idle lock on and notification text hidden; a new value that decides on privacy gets its safe answer there too (`JsonFileUserPreferencesStore`).

## Local data

- **Signing out, switching server or removing a server never deletes local data** (owner rule). Only the session token goes. Store, keys and media cache stay. Deleting local data needs an owner decision; do not add a "clean up for privacy" step. The one exception: at start the files of earlier store formats (`workspace.db*`, `store-<smaller number>`) are deleted (`OldStoreSweep`).
- **The data opens only with the server's value** (owner rule, D17). Never open a store, the media cache or a key without it, never write the value or the data key anywhere, and never show a closed account's conversations, people or counts. After 15 minutes without a connection the account closes (`AppShellViewModel.OfflineCloseAfter`): drafts and kept messages are written first. No answer and a refusal move and delete nothing. State that must survive a close goes into the store or into the shell's copy taken before the close; a session is attached only once its data is open.
- **A lost OS wrap key is permanent**: never delete what it protected, never make a key over it. Only a sign-in by hand renames it aside first. A locked or unreachable store is temporary: "try again later", write nothing, stay signed in. An empty libsecret lookup alone never means "no key". `docs/client-secret-storage.md` is the reference.
- Folder names come from `ServerScopeKey`; a path never contains an e-mail or a name.
- The local store is Nalix.Database (`ui/Nx.UI.Storage/LocalStore`), referenced by that project only. Rows are a `Guid` key, the columns a search needs and the JSON of `LocalStoreJsonContext`. Table types change under the engine's schema upgrade; a change it cannot make needs the next `ClientStoragePaths.StoreFolderName`, and the fixture `tests/app/Nx.UI.Tests/LocalStore/Files/store-1.zip` fails when a package update cannot read today's files.
- All engine calls run on the store's ordered queue. A removed row leaves the disk only at a checkpoint (`CheckpointSchedule`): call `NoteRemoval` or `NoteErasure` in a write that removes text or a person.
- `Build()` is tried first. `OpenRescue` runs only on a set-aside copy, never on the live folder. A busy file, no access, a full disk, a newer format or a missing key moves and deletes nothing; never one `catch` for these and damage.
- The types of `LocalStoreJsonContext` are the on-disk format: their JSON names are listed in `StoredNamesTests`, and a renamed property keeps its old name with `[JsonPropertyName]`. A stored row holds facts (a role, an e-mail), never translated text: the word is made when it is shown and again on a language change (`MemberSecondLine`). A property a stored row lacks reads as null, whatever its initialiser says.
- No cache outlives its scope: no static cache, no view model shared between servers.
- Group participant names and looked-up phone numbers are never written to the local store or to a log (structure tests guard this).

## Push

The client shows only the fixed title and body the server sent; a push never carries message text (D17). `DesktopAlerts` makes the desktop's own notifications: they carry a name and a text, so whatever takes a message out of view must reach `MessagesRemoved`, and the lock and a closed account clear them. `google-services.json` is never committed; without it the Android head builds and simply has no token.

## Tests

- `tests/app/Nx.UI.Tests` needs no display and no Docker. A test goes into the folder of its feature, named like the folders of the code under test; the headless setup is in `Fixtures/`, the doubles of the workspace in `Fixtures/FakeWorkspace` and the small shared fakes in `Fixtures/Fakes`.
- A test class that touches any Avalonia type is in `[Collection("Headless")]` and runs its body on the shared session from `Fixtures/HeadlessCollection.cs`. No other collection name, no Avalonia xUnit attributes, no second platform start: `HeadlessPlatformOwnershipStructureTests` fails otherwise. Copy an existing `*HeadlessTests` class.
- View-model tests use `FakeWorkspaceShell`, the `Fake*` doubles and `FakeTimeProvider`. Pure view-model tests need no collection.
- To look at a change, a headless test draws the view and `ViewPictures` writes a light and a dark picture when `NX_TEST_PICTURES` names a folder; no display is needed.

## Mobile heads

- `app/Nx.Android` needs the Android workload; CI builds it on Linux when client code changes. `app/Nx.iOS` needs macOS and is built by the workflow `iOS app` (`ios.yml`) alone, by hand or weekly, which also starts it in a simulator; no PR check builds it (guide: `docs/deploy/ios.md`). In a cloud session the Android head compiles once the workload and an Android SDK are installed; the iOS head does not: say so when you change it. Keep shared logic in `app/Nx.Shell` or `ui/`, where it is compiled and tested.
- A phone only says which newer version is out (owner decision, prompt 835): `PhoneAppUpdateService`, set by both heads. Nothing on a phone downloads or opens it: no link, button or address. The version is the only thing an iPhone or Android build compares, so a released build needs `-p:Version`.
- On Android, never ask a Java object for an interface with `as`, `is` or a C# cast: it can give null for what is there (every member signed in again after each closing). Use `JavaCast<T>()`.
- The Android head is released trimmed and AOT compiled, from the Release settings of `Nx.Android.csproj`, and only after it has started in an emulator (`scripts/android-emulator-check.sh`); the workflow `Release: Apps` also publishes the desktop head with Native AOT. Nothing publishes the iOS head. Do not set `InvariantGlobalization` on any head: Vietnamese casing and collation need the culture data.
