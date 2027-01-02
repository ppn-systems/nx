# 864 — Handlers take the services they use; the host no longer calls the contact service an inbox

> **Type:** refactor
> **Scope:** `host`
> **Depends on:** 854, 855, 859 and 860 merged. 852, 863, 865 and 866 run at the same time: 863 adds two services of staff records to the host, 865 works in `HostWorkers` and the workers, 866 in the SQL helpers of the stores.
> **Declared paths:**
> - `server/Nx.Abstractions/Omnichannel/**`, `server/Nx.Application/Omnichannel/{Inbox,Contacts}/**`, `server/Nx.Application/Omnichannel/OmnichannelService.cs`, `server/Nx.Domain/Omnichannel/{Inbox,Contacts}/**`
> - `server/Nx.Handlers/Omnichannel/**`, `server/Nx.Host/**`
> - `server/Nx.Infrastructure/**`: the renamed SQL classes, the state numbers, and a `using`
> - every other file under `server/`, `satellites/` and `tests/`: only a `using` or the name of a moved or renamed type
> - `tests/server/**`, `tests/contracts/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/**`: paths, names and the stale line of `deploy-and-ci`

**Skills:** `omnichannel`, `wire-and-handlers`, `deploy-and-ci`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. There are two ways a handler gets its service, and a new omnichannel feature has to guess which one; the host calls three things an inbox that are none.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Remove the facade IOmnichannelService / OmnichannelService: 19 one-line forwards over 9 services (SC-01)

**What is wrong.** server/Nx.Application/Omnichannel/OmnichannelService.cs:24-162 has 9 constructor arguments and 19 methods that only forward; its own summary calls it a 'thin facade for the handlers'. server/Nx.Abstractions/Omnichannel/IOmnichannelService.cs repeats all 19 signatures and docs, which already stand in IChannelAccountService, IChannelAccountManagerService, IConversationSyncService, IConversationHistoryService, IConversationAssignmentService, IOutboundMessageService, IChannelMessageActionService, IAccessTokenAccountService and IConversationMarkerService. None of these 9 has another implementation or a test double; they exist only to be wrapped. Every newer omnichannel feature (deals, tags, quick replies, polls, friends, follow-ups, contacts, customers, routing) hands its own interface to its handler, so there are two patterns. The field for IConversationAssignmentService is still called _workflow, the name before prompt 822.

**Checked by a second reader.** True: 9 injected collaborators, pure delegation, no logic. The facade type is named in 34 files (10 production, 17 through the test composer). Better of the pair with SE10: its caller count is right, SE10's 12 is not.

**Do.** Delete IOmnichannelService and OmnichannelService. Add a record OmnichannelServices (Nx.Host/Composition, same shape as ChatServices) with the nine services. Split OmnichannelHandlers into OmnichannelAccountHandlers and OmnichannelConversationHandlers (prefix as in the sibling handler classes); the account class keeps the present [PacketHandler] string, the conversation class gets its own. The other three handler classes take the single services they use. OmnichannelServiceComposer in the tests returns the record. Update the handler names in WireHandlerParityTests. Do it before SE01 in the same series.

**Mind.** Wiring only, no behaviour. WireHandlerParityTests holds handler names as text. 23 of the 33 files are tests that build or name the facade. HostServices and Startup are edited by most features, so do it when nothing else runs there.

### 2. Names left behind by the last rename, and shared SQL pieces named three ways (SE16)

**What is wrong.** HostServices.OmnichannelInbox holds IContactService and OmnichannelComposition.CreateInboxService returns ContactService. PostgresStores.InboxQuery is a PostgresInboxStore. OmnichannelStores.MessageActions is an IReactionJobStore. StorageServices.Inspector and _inspector in StoragePendingObjectSweeper are an IStoredObjectClient. Startup and PostgresHost use omniXxxFactory although the glossary bans 'omni'. Shared SQL: most classes end in SqlColumns, but PushDeviceSqlFragments does not, and the file ChannelAccountSqlFragments.cs declares ChannelAccountHealthFragments. SqlSmokeCatalog.IsColumnListClass knows only the suffix SqlColumns, so it does not recognise those two. ChannelAccountSqlFragments.cs:16-18 and AccessTokenAccountSql.cs:17 keep their own copies of account state numbers outside SqlEnumValues, whose values a test pins.

**Checked by a second reader.** The names are as said. It takes the Host part of EX13, so that is done once.

**Do.** HostServices.OmnichannelInbox to OmnichannelContacts (its siblings carry the prefix), CreateInboxService to CreateContactService, PostgresStores.InboxQuery to Inbox, OmnichannelStores.MessageActions to ReactionJobs, StorageServices.Inspector and _inspector to ObjectClient, [PacketHandler("Nx.OmnichannelInbox")] to "Nx.OmnichannelContacts". Leave the omni*Factory parameters: SE01 removes them. PushDeviceSqlFragments to PushDeviceSqlColumns and ChannelAccountHealthFragments to ChannelAccountHealthSqlColumns with matching file names. State numbers to SqlEnumValues.

**Mind.** Very low. The smoke catalog may need entries for the newly recognised pieces.

### 3. Leftovers that send the reader to the wrong place: 'Inbox' for the contact service in the Host, and two stale skill lines (EX13)

**What is wrong.** server/Nx.Host/Composition/HostServices.cs:68 'IContactService? OmnichannelInbox'; Startup.cs:58,133,162 omniInboxFactory; OmnichannelComposition.cs:355 CreateInboxService returns ContactService; PostgresStores.cs:62 InboxQuery is a PostgresInboxStore; OmnichannelContactHandlers.cs:26 [PacketHandler("Nx.OmnichannelInbox")]. IContactService, ContactService, ContactProfile and ContactLogging still live in folders and namespaces called Omnichannel/Inbox in Nx.Abstractions, Nx.Application and Nx.Domain. .agents/skills/deploy-and-ci/SKILL.md:64 says 'Feature switches for Zalo default to off', which contradicts the later owner decision recorded in the omnichannel skill.

**Checked by a second reader.** The Host names are in SE16. The stale skill line is true: deploy-and-ci line 64 says Zalo switches default to off, the omnichannel skill records the owner's decision of 2026-12-31 that built features are on. Contracts already have Omnichannel/Contacts, so the server folder Inbox is the odd one.

**Do.** 1. Correct deploy-and-ci: a switch for a built Zalo feature defaults to on and turns it off. 2. Move IContactService, IContactRealtimeNotifier, ContactService, ContactLogging, ContactProfile, ContactPhoneSource, PhoneDuplicate and VietnamesePhoneDetector from Omnichannel/Inbox to Omnichannel/Contacts in the three server projects; InboxFilter* stays in Inbox. Host names through SE16.

**Mind.** Low, mechanical. Check whether anything reads the PacketHandler name in metrics or logs.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Wiring and names only. Every packet keeps its right, its limits and its answer; no attribute of a handler method changes except the handler name. The pull request holds the list of opcodes with handler method and permission before and after, produced by a script, with no difference but the class and handler names.
- The text that restates an owner decision in a skill is not edited, except the line on Zalo switches, which contradicts one.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The host starts in the smoke test and answers every omnichannel packet: the parity test and the list of the pull request show it
- [ ] `git grep` finds neither `IOmnichannelService` nor `OmnichannelInbox` outside `docs/execution/`
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
