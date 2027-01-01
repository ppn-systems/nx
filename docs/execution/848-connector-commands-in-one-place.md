# 848 — Commands to the connectors: one typed place for both ends

> **Type:** refactor
> **Scope:** `omnichannel`
> **Depends on:** nothing. 845 to 847 and 849 to 851 run at the same time. The parts on the connectors themselves follow later.
> **Declared paths:**
> - `server/Nx.Abstractions/Omnichannel/**`, `server/Nx.Domain/Omnichannel/**`, `server/Nx.Application/Omnichannel/**`, `server/Nx.Infrastructure/{Omnichannel,Persistence}/**`, `server/Nx.Host/Omnichannel/**`
> - `satellites/**`
> - `tests/server/**`, `tests/satellites/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `deploy/docker/**`: only if a path of a moved file stands there
> - `.agents/skills/omnichannel/**`, `.agents/skills/postgres-and-tenancy/**`

**Skills:** `omnichannel`, `csharp-conventions`, `postgres-and-tenancy`, `testing`, `wire-and-handlers`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Host and connector agree on commands today by spelling the same words twice.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Connector command requests: the shared types sit in Infrastructure, so Application writes the same JSON by hand in seven services (SC-02)

**What is wrong.** server/Nx.Infrastructure/Omnichannel holds the typed requests ThreadActionRequest, HistoryFetchRequest, PollReadRequest, PollActionRequest, FriendCommandRequest and EgressProxyCommandRequest plus the source-generated OmnichannelPayloadJsonContext. The Zalo connector reads with them (for example ZaloThreadCommandHandler.cs:217). Application may not reference Infrastructure, so each writer spells the keys again: ChannelMessageActionService.cs:327, ConversationHistoryService.cs:154, ChannelPollService.cs:177, ChannelPollActionService.cs:399 and 433, ChannelFriendInviteService.cs:239, ChannelFriendRequestService.cs:227 and, by string.Concat, EgressProxyService.cs:207. 'msgId', 'cliMsgId', 'beforeTsMs', 'providerPollId', 'chosen', 'wish' match only by care; a wrong key gives a null or default field in the connector, not a compile error. ChannelFriendRequestService.cs:202-225 also reads a result with JsonDocument although FriendCommandResultPayload exists.

**Checked by a second reader.** True: the Zalo handlers read with typed records while Nx.Application writes the keys by hand, because it may not reference Nx.Infrastructure. Two details are wrong. (1) A ninth writer is missing: ChannelAccountService.cs:129 (BeginLogin, tosWarningVersion and proxyId). (2) WhenWritingNull does not keep the text the same for PollActionRequest: one record serves vote, end and create, so its empty lists and default numbers would also be written.

**Do.** Folder server/Nx.Abstractions/Omnichannel/Commands: ThreadActionRequest, HistoryFetchRequest, PollReadRequest, FriendCommandRequest, FriendCommandResultPayload, EgressProxyCommandRequest, ConnectorCommandResultPayload, a new BeginLoginRequest(TosWarningVersion, ProxyId?), and PollActionRequest split into PollChoiceRequest (vote, end) and PollCreateRequest. Own source-generated ConnectorCommandJsonContext: CamelCase, WhenWritingNull. Replace all nine hand writers and ReadDisplayName. Nx.Infrastructure/Omnichannel keeps InboundEventPayload with its context; PostgresAdvisoryLockSession moves to Nx.Infrastructure.Persistence. Results used to omit default values (WhenWritingDefault), so check every test that compares result JSON as text. Do SC-11 and SE04/SA05 in the same series. Needs an AOT publish of Host and Zalo.

**Mind.** The existing context leaves out default values (WhenWritingDefault), so 'multiple': false, 'seq': 0 or a zero kind would no longer be written. Give the new context DefaultIgnoreCondition.WhenWritingNull so the text stays the same. Tests that assert property names (ChannelPollServiceTests.cs:72, ConversationHistoryServiceTests.cs:98) prove it. The file number is an estimate from the usings. AOT publish must run.

### 2. ConnectorCommandRecord.ResultJson holds the request first and the result later (SC-11)

**What is wrong.** server/Nx.Domain/Omnichannel/Accounts/ConnectorCommandRecord.cs:35. All writers in Nx.Application put the request into it ('ResultJson = BuildRequest(...)': ConversationHistoryService.cs:143, ChannelMessageActionService.cs:320, ChannelFriendRequestService.cs:451, EgressProxyService.cs:207), and every Zalo handler parses the request from it ('ParseRequest(command.ResultJson)', 8 places). Seven members of ConnectorCommandKind need the sentence 'the request JSON ... is replaced by the result'.

**Checked by a second reader.** True, and the same proposal as SA10. 44 files name the member. PayloadJson is free on this record and is the word the inbound event record already uses. The mapper reads by ordinal, so the column 'result' stays.

**Do.** Rename ConnectorCommandRecord.ResultJson to PayloadJson with the summary 'The request while the command waits or runs; the result once it ended'. In the same pull request take SA10's second part: one generic ZaloCommandPayload.TryRead<T>(string, JsonTypeInfo<T>) in place of the five ParseRequest methods. Do it in the series of SC-02. Drop the repeated explanation on ConnectorCommandKind.

**Mind.** Name only. Check raw-SQL tests that use the column name; it does not change.

### 3. The command queue between host and connectors uses raw status and reason words, in a namespace that does not name it (SE04)

**What is wrong.** server/Nx.Infrastructure/Omnichannel (12 files, imported by 54) holds the JSON payloads of the queue, yet reads like the store folder Persistence/Omnichannel. Writers in eight Zalo command files build about 35 `new ConnectorCommandResultPayload("failed", null, 0, null, null, "...")`, and satellites/Nx.Connector.Zalo/Commands/ZaloFriendCommandHandler.cs does the same with FriendCommandResultPayload. The reader, server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs:160-190 and 360-400, switches on the same literals, and a word it does not know becomes Failed or None without an error. Constants exist only for ZaloSignInReason and ZaloEgressProxy.Reason. Send failures already have the right pattern: OutboundFailureCodes plus OutboundFailureCodeGuardTests. PostgresAdvisoryLockSession is in this folder too, but only ZaloUidLeases and two tests use it.

**Checked by a second reader.** The literals are real, and the same finding as SA05. The namespace rename is not needed: once SC-02 moves the command payloads to Nx.Abstractions, only InboundEventPayload and its context remain in Nx.Infrastructure/Omnichannel. Renaming 54 files before that would be done twice.

**Do.** No namespace rename. Move the payloads under SC-02. Do the vocabulary once: const classes ConnectorCommandStatuses and ConnectorCommandReasons beside the payloads in Nx.Abstractions/Omnichannel/Commands (the place for SA05 too), factories ConnectorCommandResultPayload.Failed(reason, accountId = null) and Of(status, accountId = null), also for FriendCommandResultPayload, and use in OmnichannelEventRelay. Stored words unchanged. PostgresAdvisoryLockSession to Nx.Infrastructure.Persistence. A guard like OutboundFailureCodeGuardTests for literals handed to these payloads or compared in the relay.

**Mind.** The words are stored in result JSON: keep their values. Most of the files are only a using change, and it touches satellites that other areas may be changing too.

### 4. PostgreSQL NOTIFY channel names are typed again in each process and each SQL class (SE18)

**What is wrong.** Consts in server/Nx.Host/Omnichannel/OmnichannelEventRelay.cs:45-63 and OmnichannelInboundWorker.cs:31, the Messenger supervisor:30-31, the Zalo supervisor:30-32 (nx_omni_outbound is in both) and the FCM PushWorker:26. The same words are inside pg_notify('nx_...') in at least five SQL classes and in migration triggers. A wrong word gives no error: the periodic sweep hides it as a delay.

**Checked by a second reader.** True: channel names are typed in Host, both connectors, FCM, SQL classes and scripts, and nx_omni_outbound twice. Better than SA06 (b): Nx.Infrastructure is referenced by every listener and by the SQL, the satellite runtime is not.

**Do.** Public static class NotificationChannels in Nx.Infrastructure/Persistence (beside PostgresNotificationListener) with every nx_* channel; listeners use it and const SQL interpolates it. Test: each name after pg_notify( in SQL classes and migration scripts is a member, and each member is notified somewhere, reading also the forms that do not stand as a plain pg_notify('...') literal. Exclude 'nx_messages' in FcmSender: that is an Android channel.

**Mind.** Very low. Migrations already applied are only read by the test.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Read D16 and the skill `omnichannel` first. Nothing that is sent to Zalo or Facebook changes.
- Commands that wait in the database during a deploy are read by the new connector: compare the JSON text before and after for every kind, and say where it differs.
- `BeginLogin` holds the version of the warning that was accepted, and the result overwrites it. Check that the audit row keeps that proof; if not, open a blocker issue.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One test for each kind of command writes it as the service does and reads it as the connector does
- [ ] The image builds of `ci.yml` (Native AOT of Host and all satellites) are green on the final head
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
