# 857 — App services: one path for a sent message, no silent fallback of the key store

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 844 merged first is best; if it is not, merge `origin/master` when told. 849, 851, 854, 855 and 856 run at the same time; `SocketSessionTransport.cs` belongs to 856.
> **Declared paths:**
> - `app/Nx.Shell/**`, except `Services/Session/SocketSessionTransport.cs`
> - `app/Nx.Desktop/**`, `app/Nx.Android/**`, `app/Nx.iOS/**`: only names
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `chat-rules`, `omnichannel`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The two ways a message is sent have drifted apart, and on Android a missing key protector would fall back to a file without a word.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. The path of a sent message exists twice and has already drifted (CB04)

**What is wrong.** app/Nx.Shell/Services/Composer/ChatMessageSendService.cs (SendInternalAsync, SendChannelAsync, BuildSent, CacheSentAsync) and AttachmentSessionService.cs (SendAsync, ForwardAsync, SendToCustomerAsync, Build) each build the sent row, map the rejection, mark the account as unable to send, mark a late reply and cache. Differences found: BuildSent always sets SenderColorIndex = 0, while Build and both model mappers use AvatarPalette.FromId for internal messages; the text path sets FailureReason.QuoteRefused, the attachment path does not; the text path stores the internal row it sent, the attachment path stores none. The block 'UpdateAsync(IsExternalSendUnavailable = true), TryGet, RaiseRoomChanged' stands three times: ChatMessageSendService.cs:138, AttachmentSessionService.cs:223, app/Nx.Shell/Services/Omnichannel/ChannelReactionSessionService.cs:87.

**Checked by a second reader.** The triple block exists (ChatMessageSendService.cs:138, AttachmentSessionService.cs:223, ChannelReactionSessionService.cs:87) and the internal attachment is not stored after sending. Two of the listed differences are smaller than said: for channel messages both paths use colour 0, so only the internal text row differs; and a file with a quote to a customer is refused before sending except on a repeat, so the missing QuoteRefused matters only there.

**Do.** (1) ChannelRoomStore.MarkSendUnavailableAsync(roomId, ct): update, then raise; used by the three. (2) One internal static SentMessageFactory for the base row (ids, sender, colour, time, state), used by BuildSent, Build and ForwardAsync; internal text uses AvatarPalette.FromId. (3) One ApplyChannelAnswerAsync(sent, outcome, deadline) for late, unavailable, transient and store. QuoteRefused goes into it only when a quote was really sent. Storing the internal attachment row is a separate commit with its own test. No change for notes.

**Mind.** Unifying the differences changes behaviour slightly (avatar colour, failure text, local copy of a sent file). State each in the PR. File count includes an estimate of tests.

### 2. Limits of the wire live in a view-model class that the session services use (CB12)

**What is wrong.** ComposerLimits (ui/Nx.UI.ViewModels/Workspace/Composer/ComposerLimits.cs:30) is used by ChatMessageSendService.cs:100 (MaxChannelMentions), ChannelContactMergeService.cs (MaxMergeSources) and TagSessionService.cs (MaxBulkConversations, MaxTagsPerConversation) in app/Nx.Shell/Services. These are the only references from Services to Nx.UI.ViewModels. The constants largely repeat bounds of the contracts, such as SendChannelMessage.MaxMentions and SetConversationTags.MaxTagIds, and merging contacts or bulk tags has nothing to do with the composer.

**Checked by a second reader.** The wrong dependency is true: three files in Services. 'So client and server cannot drift' is not: ComposerLimits already takes its values from the contract constants. Moving the class touches 45 files for no gain.

**Do.** In ChatMessageSendService, ChannelContactMergeService and TagSessionService use SendChannelMessage.MaxMentions, MergeContacts.MaxSourceContactIds, BulkTagConversations.MaxConversationIds and SetConversationTags.MaxTagIds directly and drop the using. Add to the layer tests that Nx.Shell.Services does not use Nx.UI.ViewModels. ComposerLimits stays. 4 files, size S.

**Mind.** Low. Check that Nx.UI.Core already sees the contract projects concerned before a constant refers to them. 45 files name ComposerLimits; leaving the composer's own limits in place reduces the diff to about 10.

### 3. Nine static *Host holders must be set by each head, and a forgotten one falls back silently (CB09)

**What is wrong.** PhoneDeviceNameHost, KeyboardHost, PhoneFileHandoffHost, ContentProtectionHost, DesktopHost, SecretProtectorHost, SessionVaultHost, AppUpdateHost, PushRegistrationHost, named in 27 files. The heads set them at different places (AndroidApplication.cs:41-51, MainActivity.cs:69-71, AppDelegate.cs:47-57, Program.cs:28-41); they are read in ShellApplication.cs:99-212, SocketWorkspaceSession.RequiredPassword.cs:29-35, ServerConnectionGateway.cs:206 and SecretProtectorFactory.cs:47. If a head forgets SecretProtectorHost, a phone falls to the file key without a word. SessionVaultHost (app/Nx.Shell/Platform/Vault/SessionVaultHost.cs) is read at ShellApplication.cs:103 and set nowhere, neither in a head nor in a test. 'TokenSource ??=' at ShellApplication.cs:99 never fires, because the default is not null. Tests save and restore the statics by hand (RequiredPasswordSessionTests, ContentProtectionTests, ServerConnectionGatewayDeviceNameTests).

**Checked by a second reader.** SessionVaultHost is dead (named only in its own file and ShellApplication.cs:103) and the '??=' at line 99 never fires, since the property starts non-null. The record with required members is too much for the rest: for most hosts null is the right value on desktop, Android sets part of them in the activity, and the heads build only in CI. The real hazard is one: on Android without a protector SecretPlatform.Other falls to FileFallback.

**Do.** Delete SessionVaultHost and the '??=' line. Rename DesktopScopeKeyStoreFactory to ScopeKeyStoreFactory and DesktopSessionTokenVaultFactory to SessionTokenVaultFactory. In SecretProtectorFactory.Create() throw when OperatingSystem.IsAndroid() and SecretProtectorHost.Protector is null, with a test through the injectable overload. No ShellPlatform record now. About 7 files, size S.

**Mind.** The mobile heads build only in CI. Android creates the application and the activity at different times, so what needs the activity must be a provider, not a value. Lower the scope to the first sentence if the mobile build is not free.

### 4. ServerConnectionGateway does four jobs and casts its ports to concrete classes (CB07)

**What is wrong.** app/Nx.Shell/Services/Connection/ServerConnectionGateway.cs, 599 lines, three interfaces. Jobs: (1) probe and pin (ProbeServerAsync, TrustAndPinHostAsync); (2) sign-in and restore (SignInWithPasswordAsync, RestoreAccountAsync, TakeStoredAccountAsync, RestoreSessionAsync); (3) _privacyClients, a registry of privacy clients that also answers 'is this account already live' through TryAdd; (4) opening and checkpointing local stores (OpenLocalStoreAsync, Follow, CheckpointOpenStoresAsync, _openStores). Casts: line 83 'knownHosts is JsonFileKnownHostStore', 195 '_vault is FileSessionTokenVault', 196 and 539 '_scopeKeyStore as FileScopeKeyStore'. IScopeKeyStore offers only GetOrCreateDatabaseKeyAsync; Unlock, SetAsideUnreadableAsync, GetStoreDirectory and GetMediaDirectory exist only on the class. With any other implementation the unlocking of D17 and the recovery of a lost key silently do not happen.

**Checked by a second reader.** The silent casts are true (lines 83, 195, 196, 539) and touch D17. But widening IScopeKeyStore forces members on EphemeralScopeKeyStore and on five test doubles that MediaDiskCache needs only for GetOrCreateDatabaseKeyAsync.

**Do.** Leave IScopeKeyStore. The gateway takes a FileScopeKeyStore? (the type DesktopScopeKeyStoreFactory.Create already returns) in place of IScopeKeyStore?, so both casts go. ShellApplication sets knownHosts.ReadConfirmedPins after construction and passes the prepareVault delegate (LostKeyRecovery) when the vault is a FileSessionTokenVault; adjust DamagedKnownHostsTests.cs:151. Then move OpenLocalStoreAsync, Follow and CheckpointOpenStoresAsync unchanged to LocalDataOpener. Rename _privacyClients to _liveSessions in place; a class of its own for it is not needed.

**Mind.** Order matters: lock of the scope, open of the store, checkpoint on suspend. Move the code without changing the order; existing tests cover sign-in and recovery. 11 files name the class. Count partly estimated.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- One commit for each part and for each of the three differences of the first part; the pull request says in one line what a person sees differently.
- The order of lock, open, checkpoint and wipe of the local store stays as it is (D17). Nobody has to sign in again.
- The phone heads build only in CI: start `ci.yml` by hand on the final head.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A file sent in an internal room is still there after a restart without a connection
- [ ] A test through the injectable overload shows that Android without a protector fails and does not write a key file
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
