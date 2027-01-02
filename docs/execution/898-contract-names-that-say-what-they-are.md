# 898 — Names in the contracts that say what they are

> **Type:** refactor
> **Scope:** `contracts`
> **Depends on:** 845 to 897 merged, except 893 and 894, which run at the same time and edit screens of `wasm/`; touch there only the lines that hold a name from this prompt. 899 runs at the same time and edits the list of permissions.
> **Declared paths:**
> - `contracts/Nx.Contracts.{Chat,Omnichannel,Storage}/**`
> - `server/**`: the files that hold one of the names
> - `socket/Nx.Socket/**`, `app/Nx.Shell/**`, `ui/**`, `wasm/Nx.Web.ViewModels/**`, `wasm/Nx.Web/**`, `satellites/**`: the lines that hold one of the names
> - `tests/**`: the same, the golden files, and the guard of part 1
> - `.agents/skills/**`, `docs/**` outside `docs/execution/`: the lines that hold one of the names

**Skills:** `wire-and-handlers`, `csharp-conventions`, `chat-rules`, `omnichannel`, `admin-portal`, `testing`, `postgres-and-tenancy`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. These parts change names in the contracts, so the golden files change once. The names of packets may change freely before the first public release; `WireProtocol.Version` stays 1, as the skill `wire-and-handlers` says.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. QrLoginFailure names a platform in a contract that is meant for all platforms (D15) (SA03)

**What is wrong.** contracts/Nx.Contracts.Omnichannel/Linking/QrLoginFailure.cs 19 and 22: ZaloUnreachable, ZaloRefused. The doc comments already say 'The platform did not answer'. The connector writes the neutral words provider_unreachable and provider_refused (ZaloSignInReason.cs 23-25), and the Host translates neutral into Zalo in server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs 166-167. Outside Capabilities/Platforms and ChannelKind these are the only identifiers under contracts/ that name a platform.

**Checked by a second reader.** True: the relay maps provider_unreachable to ZaloUnreachable, a platform name in a shared contract (D15). EX09 repeats it; the part on failure codes stays there.

**Do.** Rename to `ProviderUnreachable` and `ProviderRefused`, numbers unchanged, everywhere they are used. Add a guard in `tests/architecture/Nx.Architecture.Tests/Omnichannel`: no identifier under `contracts/` names a platform, outside `ChannelKind` and the folder `Capabilities/`. It reads identifiers, not comments or texts.

**Mind.** Very low: values and bytes do not change. Visible texts stay. QrLoginFlow.cs belongs to the portal, which is being redesigned, so do it after those prompts.

### 2. Storage packets: two pairs differ by one word that hides what they return, and reads are called 'Request' instead of 'Get' (SA12)

**What is wrong.** RequestObjectUpload and RequestObjectDownload answer with a ticket for the sidecar (SidecarBaseUrl, PresignTicket), while RequestObjectUploadLink and RequestObjectDownloadLink answer with a finished URL. The first pair does not say 'ticket'; the socket library already does (ObjectUploadTicketOutcome, IStorageSocketClient.cs 18 and 32). RequestStorageUsage, RequestStorageLevel and RequestLibraryFigures are plain reads; the other contract areas name such reads Get... or List..., and the socket methods of the first two are already GetStorageUsageAsync and GetStorageLevelAsync (46 and 49).

**Checked by a second reader.** True: beside RequestObjectUploadLink the plain name does not say that it returns a ticket, and the other contract areas read with Get or List. The socket methods already use the Get names for the first two reads.

**Do.** RequestObjectUpload to RequestObjectUploadTicket, RequestObjectDownload to RequestObjectDownloadTicket, RequestStorageUsage/StorageLevel/LibraryFigures to GetStorageUsage/GetStorageLevel/GetLibraryFigures, each with Reply, opcode constant, server Outcome/Command type, handler and the socket method where it differs. Numbers and layout unchanged. My grep counts more files than 28 (38 name the upload packet or its siblings). Same pull request as SA14, so the golden files change once. Portal callers of the library packets wait for the running prompts.

**Mind.** Golden manifests and the opcode constants change in names. Otherwise mechanical.

### 3. Small contract names that do not follow their own area (SA14)

**What is wrong.** (1) The type is QuickReplyWire and the list packet ListQuickReplies, but the writes are UpsertQuickReplyTemplate and DeleteQuickReplyTemplate (0x4042, 0x4044). (2) ReactMessage (0x4064) stands beside SendChannelMessage and RecallChannelMessage and reads like the chat packet SetReaction. (3) The folder and namespace Nx.Contracts.Identity.People holds one file, PeopleSort, while ListPeople, PersonRowWire and PeopleSignInFilter, which use it, are in Nx.Contracts.Identity.StaffRecords.

**Checked by a second reader.** (1) is right. (2) is right in intent; the packet sets or clears a reaction (None clears), so a Set name fits, but it should name the message like its neighbours. (3) is the wrong direction: with SC-06 the list of people becomes its own feature, and a caller without the staff right uses it, so the namespace People should be filled, not removed.

**Do.** Only (1) and (2). `UpsertQuickReplyTemplate` with its reply to `UpsertQuickReply`, `DeleteQuickReplyTemplate` to `DeleteQuickReply`, also the command, the outcome and the methods of server and socket that carry the long name. `ReactMessage` to `SetChannelMessageReaction`. Part (3) was done by an earlier prompt. Opcode numbers and layout stay.

**Mind.** Very low. Golden manifests change in names only. Do it together with SA12, so the manifests change once.

### 4. 'Contact' means a colleague in chat and a customer in the inbox, with nearly identical names (EX11)

**What is wrong.** Contracts hold both ContactsChangedEvent (Nx.Contracts.Chat, opcode 0x2803, colleagues and friends; 7 files) and ContactChangedEvent (Nx.Contracts.Omnichannel, 0x4807, a customer; 9 files), one letter apart. SyncContacts/SyncContactsReply (chat) stand beside GetContact/UpdateContact/MergeContacts (customers). In socket/ the bare name IContactSocketClient is the colleague client and the customer one had to become IChannelContactSocketClient, while on the server IContactService is the customer service and the colleague one is IFriendshipService: the bare word flips between layers. The names of SyncContacts and FriendContactWire were kept in prompts 822-824 only because wire names were excluded. Words per layer: organization, unit, quick reply: the same everywhere. Member (account) / person, staff record (personnel file): distinct and consistent. Room (internal) / conversation (customer): clear on the server; the client's shared list item is a 'room' for both. Customer: omni_contact in the database, Contact on the server and wire, Customer for care, client and portal. Inbox: InboxStore, InboxFilter; leftovers in the Host (EX13). Account: ChannelAccount / MemberAccount. File: storage_object / StorageObject (row), StoredObject (bytes), Attachment (message), StaffFile, LibraryFile: real differences. Deal, pipeline, stage: consistent, except table omni_deal_step, which logs moves between stages. Follow-up on server and socket, CustomerTask in the client, Tasks in the portal; Reminder is another thing (rooms, staff). Channel: both a chat channel (CreateChannel) and a platform (ChannelMessage, CreateChannelPoll).

**Checked by a second reader.** ContactsChangedEvent and ContactChangedEvent are one letter apart with different meanings; the glossary already says 'Contact = outside customer, not friend' and kept the wire names only because they were out of scope. FriendContactWire is an accepted friend, so 'Friends' is correct. But the client screen is called Contacts and holds friends, groups and requests, so its session types should stay.

**Do.** Contracts: folder and namespace `Nx.Contracts.Chat/Contacts` to `Friends`, `SyncContacts` with its reply to `SyncFriends`, `ContactsChangedEvent` to `FriendsChangedEvent`, `FriendContactWire` to `FriendWire`. Server: `ChatContactHandlers` to `ChatFriendHandlers`, `ChatServices.Contacts` to `Friends`, `SyncContactsResult` to `SyncFriendsResult`; the folders `Chat/Contacts` in `Nx.Domain`, `Nx.Abstractions` and `Nx.Abstractions/Persistence` hold friends and conversation labels: friends and the policy for strangers go to `Friends`, labels to `Labels`, as the contracts name them. Socket: `IContactSocketClient` and its class to `IFriendSocketClient` and `FriendSocketClient`. Leave `ContactSessionService`, `IContactWorkspaceSession` and the screen types of `ui/` and `app/`: that screen holds friends, groups and requests. Do not give the name `IContactSocketClient` to anything in this pull request.

**Mind.** Mechanical; three golden files and WireProtocol.Version. SyncContacts may also return colleagues who are not friends (ContactRelationshipKind), so confirm that 'Friends' is right, else use 'Colleagues'. Do not reuse the name IContactSocketClient in the same PR.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Opcode numbers, orders of members, types and limits stay. Show it: with the old names put back by script, the three golden files are equal to those of `master`, apart from the order of lines sorted by name.
- Names that are stored or that somebody reads stay: tables and columns, audit actions, log event ids, resource keys, environment variables. A name inside a stored or logged text is such a name.
- When 893 or 894 is merged, merge `origin/master` and rename what it brought.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The table of old and new names is in the pull request
- [ ] The comparison of the golden files with the old names put back is in the pull request
- [ ] The new guard fails when a member `ZaloRefused` is put back, shown once and taken back
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. In `wasm/` and `tests/wasm/` nothing beyond the lines the declared paths allow.
