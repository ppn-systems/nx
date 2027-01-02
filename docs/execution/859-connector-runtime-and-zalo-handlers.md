# 859 — The loop of connector commands is shared, the Zalo handlers each do one thing

> **Type:** refactor
> **Scope:** `omnichannel`
> **Depends on:** 848 merged. 852, 854, 855, 857, 858 and 860 run at the same time. 855 takes the list of organizations out of the registry store and edits both supervisors; 860 edits the two message senders, Nx.FCM and the capability table.
> **Declared paths:**
> - `satellites/Nx.Satellites.Runtime/**`, `satellites/Nx.Connector.Zalo/**`, `satellites/Nx.Connector.Messenger/**`, except the two `*MessageSender.cs`
> - `tests/satellites/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `deploy/docker/**`, `docs/deploy/secrets-and-variables.md`: only if a moved file is named there
> - `.agents/skills/omnichannel/**`: paths and names, never the text that restates an owner decision

**Skills:** `omnichannel`, `testing`, `csharp-conventions`, `deploy-and-ci`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The next platform would have to copy the loop that decides whether a command runs once or twice, and one branch in the Zalo handler would take back a friend request where it should answer one.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. ZaloFriendCommandHandler holds two different flows, and its provider switch sends accept and decline to the 'undo' call (SA02)

**What is wrong.** satellites/Nx.Connector.Zalo/Commands/ZaloFriendCommandHandler.cs, 567 lines, 5 modes. Flow A (find, send, undo): RunAloneAsync 136, CallAndRecordAsync 208, TargetStillSentAsync 463, FinishUndoAsync 478, FinishFailureAsync 488, RefuseAsync 514, FinishAsync 532. Flow B (answer a received request): AnswerAloneAsync 297, RefuseAnswerAsync 397, FinishAnswerAsync 410; it uses IChannelFriendInviteStore, which flow A never touches. They share only the account gate, IsPaused and the command write. The switch at 229-239 lists Accept, Decline and default together with Undo, so they call UndoFriendRequestAsync. Nothing reaches it today: RunAsync sends those modes to flow B, or to a refusal when the command has no account. A wrong branch added later would withdraw a request instead of answering it. Commit 4d9f4fbff added flow B as 174 changed lines in this file. IChannelFriendInviteStore is an optional parameter, so flow B needs a null check and an 'unsupported_command' path that production never uses.

**Checked by a second reader.** Confirmed: Accept and Decline fall into the branch that calls UndoFriendRequestAsync (not reached today), and flow B alone uses the optional invite store.

**Do.** Three types in Commands/: ZaloFriendRequestCommandHandler (FindAsync, SendAsync, UndoAsync and the members of flow A), ZaloFriendAnswerCommandHandler (AcceptAsync, DeclineAsync and the members of flow B, with the invite store required) and ZaloFriendTurns (the account gate, _unrecordedBlocks and IsPaused), one instance shared by both, as ZaloPollTurns already is for polls. Each handler gets its own mode enum, so the fall-through cannot be written. ZaloCommandProcessor.HandleAsync points its five cases to the two handlers. As proposed: ZaloFriendRequestCommandHandler, ZaloFriendAnswerCommandHandler (invite store required), and ZaloFriendTurns as the single shared owner of the gates, the unrecorded blocks and IsPaused, one instance built in Program.cs. Two mode enums, switches without a default that calls Zalo. Update the paths in ZaloFriendRequestStructureTests and also GroupParticipantsStructureTests.cs:21, which the proposal misses.

**Mind.** The gate and the unrecorded blocks must stay one shared instance, or a block found by one handler no longer pauses the other. ZaloFriendRequestStructureTests reads these files by name.

### 2. The loop that claims and runs connector commands exists only inside the Zalo command router (SA04)

**What is wrong.** satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs does two jobs. Job 1, not about Zalo except for the ChannelKind argument: ProcessOrganizationAsync, WhenIdleAsync, HandleSafelyAsync, ReleaseAsync and the _running table (claim under a stop-bounded write, give back what did not start, fault barrier, drain). Job 2: build the handlers and the switch over ConnectorCommandKind. Messenger has no commands, so the next platform that signs in, recalls or marks as seen has to copy job 1, where a mistake runs a command twice. The constructor has 19 parameters, 9 of them optional; Program.cs passes all of them, so every 'x is null ? UnsupportedAsync' branch exists for tests only. The file is among the most changed in satellites/ (6 commits since October).

**Checked by a second reader.** True: claim, release, barrier and drain name Zalo only by one ChannelKind argument, and of the 19 constructor parameters 9 are optional. Extraction before the third platform is justified because this loop decides whether a command runs twice.

**Do.** ConnectorCommandPump in Nx.Satellites.Runtime/Commands and ZaloCommandRouter with required, finished handlers. Do it after SC-02: the result payload then lives in Nx.Abstractions, which the runtime may name, so the pump writes the internal_error result itself and needs no crash delegate. The pump's log events go to RuntimeLog.cs with new unique ids. After SA02.

**Mind.** The order on a stop (claim, give back, drain) is delicate; ZaloShutdownTests and ZaloConnectorConcurrencyTests must pass unchanged in meaning. Log event ids: keep the numbers or state the change.

### 3. A third connector would copy the settings, the channel names and six log lines (SA06)

**What is wrong.** ZaloConnectorOptions.cs 13-26 and 66-91 and MessengerConnectorOptions.cs 13-23 and 44-93 both contain: the variable name NX_POSTGRES_CONNECTION_STRING, NX_ENVIRONMENT with the default 'production', the sweep interval with the same 120-second limit and the same comment about served_at, and the call timeout with the same 40-second limit and the same hand-written error. ZaloMediaOptions and MessengerMediaOptions both read NX_S3_BUCKET, the host suffixes and the size limit. 'nx_omni_outbound' is a constant in MessengerConnectorSupervisor.cs 30 and in ZaloConnectorSupervisor.cs 31. NotificationPayload.TryReadOutbound is also used for the media and marker channels. SweepFailed, SweepItemFailed, ListenerFailed, OutboundPumpFailed, OutboundSendTimedOut and the observer factory CreateListenerErrorObserver are declared in both connectors.

**Checked by a second reader.** True for settings and log events. (b) is replaced by SE18. Building variable names from a prefix makes them impossible to find by search and hides them from tests that look for the text.

**Do.** (a) ConnectorSettings (ConnectionString, Environment, SweepInterval, CallTimeout) in Nx.Satellites.Runtime/Configuration with Load(EnvironmentReader, string sweepVariable, string callTimeoutVariable): full names as arguments, the limits 120 and 40 owned there. (c) Rename NotificationPayload.TryReadOutbound to TryReadAccount. (d) The five shared events to RuntimeLog with ids free in the repository; ConnectorRunLoop logs sweep and listener failures itself. (b) through SE18.

**Mind.** Environment names stay. Some log event ids change, so name them in the pull request. DeploymentConfigParityTests may search for the variable names as text, and names built from a prefix are not found that way; if so, pass the two full names instead of a prefix.

### 4. The connector runtime has an unused registry and type parameters that only ever have one value (SA09)

**What is wrong.** satellites/Nx.Satellites.Runtime/Ports/ConnectorRegistry.cs is used by no production code, only by ConnectorRegistryTests.cs; each process is exactly one connector, so there is nothing to look up. AccountPassPump<TScope> is always AccountPassPump<OrganizationId> in production (tests use int). AccountSnapshotReader.ReadAsync<TOrganization, TRecord> and AccountReadOutcome<,> are used only with <OrganizationId, ChannelAccountRecord>, in both supervisors. ServedAccountStamp has the same type parameter. The same project already uses OrganizationId directly in IMessageSender, OutboundDeliveryLoop and OutboundJobLedger.

**Checked by a second reader.** True: ConnectorRegistry has no production caller, and the type parameters have one value in production. But the skill sentence 'resolved by interface cast' restates D15 (b): only the owner changes it, and it is not made wrong by deleting a registry.

**Do.** Delete ConnectorRegistry and ConnectorRegistryTests. Make AccountPassPump, AccountSnapshotReader, AccountReadOutcome and the ServedAccountStamp method non-generic over OrganizationId; the reader takes IChannelAccountStore (and the registry store) instead of delegates where that fits both supervisors. Keep IChannelConnector. Do not edit the skill's D15 text; mention it to the owner in the pull request.

**Mind.** Very low. The pump tests must use an OrganizationId. The skill restates D15 (b) in full, so show the owner the changed sentence.

### 5. The folder split was not carried into Nx.Connector.Zalo: Runtime/ holds four subjects, and the provider interface is in a file named after another type (SA15)

**What is wrong.** satellites/Nx.Connector.Zalo/Runtime has 17 files. Proxy: ZaloEgressProxy, ZaloProxyFactory, ZaloProxyProbe, ZaloProxyResolver. Markers: ZaloConversationMarkerFlusher, ZaloConversationMarkerPuller, ZaloMarkerApi. Backfill: ZaloBackfillCoordinator, ZaloBackfillPolicy. The rest is the session runtime. IZaloSessionApi, with 19 methods the whole surface to Zalo.Net and used by senders, commands, media and inbound, sits with its implementation in ZaloClientFactory.cs 30 and 96. Prompts 811-825 did not split the connectors; FolderSizeTests allows 25 files, so nothing reports it.

**Checked by a second reader.** True: 17 files with four subjects, and IZaloSessionApi cannot be found by file name. Low priority; moves only.

**Do.** Folders Proxies, Markers, Backfill and Api with matching namespaces; IZaloSessionApi and ZaloSessionApi in Api/ZaloSessionApi.cs, ZaloMarkerApi beside it. ZaloFriendRequestStructureTests (s_answerCallSites 'Runtime/ZaloClientFactory.cs'), ConversationMarkerStructureTests, ZaloPollStructureTests and GroupParticipantsStructureTests hold paths. After SA02 and SA04.

**Mind.** Only moves and usings. ConversationMarkerStructureTests, ZaloPollStructureTests and ZaloFriendRequestStructureTests hold paths as text. Do it after SA02 and SA04, so files move once.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- D16: nothing acts without an agent, no limit, pause or spacing changes, and no call to Zalo is added or repeated. The pull request names each provider call before and after.
- The order on a stop (claim, give back, drain) stays. `ZaloShutdownTests` and `ZaloConnectorConcurrencyTests` keep their assertions.
- Where the text says SC-02 or SE18: both are done (prompt 848, `Nx.Abstractions/Omnichannel/Commands` and `NotificationChannels`).
- Prompt 848 made a sign-in and a proxy check with an empty payload end as `proxy_unavailable`; add the two tests that pin this.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test shows that accept and decline never reach the call that takes a request back
- [ ] A test of the shared loop uses a made-up second platform: a command is run once, given back on a stop, and ends as failed when its handler throws
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
