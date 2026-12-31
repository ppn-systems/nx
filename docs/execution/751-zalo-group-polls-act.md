# 751 — Vote in, end and create the polls of a Zalo group

> **Type:** feat
> **Scope:** `contracts/omnichannel`, `satellites/connector-zalo`, `server/omnichannel`, `ui/composer`, `ui/timeline`, `wasm`
> **Depends on:** 750
> **Declared paths:** at the end of this file

## Context

An agent votes as the connected account, ends a poll the account created, and creates one. D16 as amended in 750: agent-initiated, rate-limited, audited with ids only. The code may merge before the owner's test on a real account; the switch stays off until after it.

## Findings

Verified in the repository:

- F1. `omni_channel_friend_request` (0026) and `PostgresChannelFriendRequestStore.TryReserveAsync` are the model: an advisory lock per account, counts, row and audit in one transaction. **The command is created afterwards, in its own transaction.** Here it must be in the same one.
- F2. `ChannelFriendRequestPolicy.PauseFor`: 2 min, 10 min, 30 min, 6 h.
- F3. `ZaloCommandProcessor.HandleSafelyAsync` gives a command back to pending on an `OperationCanceledException` during a stop, and it is then run again. After an act has left, that exception must not get out of the handler.
- F4. A running command is never claimed again. `UpdateConnectorCommand` writes without a condition.
- F5. The connector itself overwrites expired commands (`ExpireStaleConnectorCommands`), so the command's state alone does not tell "never sent" from "sent, no answer".
- F6. `ConversationOutboundPolicy` answers true for every action in a direct chat. `GroupOutboundPolicyParityTests` throws for a new `AgentOutboundAction` until the client has a rule, and demands true for a room without a channel that is not a group.
- F7. `CustomerConversationToolsTests` and `CustomerConversationToolsHeadlessTests` pin that customer rooms offer no poll.
- F8. `QrLoginWarningVersion` is written only when an administrator starts a QR sign-in. Raising it asks nobody whose account is already connected.
- F9. `AuditAction` ends at 95; the gap 87-89 is not filled.
- F10. The call timeout is at most 40 s. Three calls can take 120 s.

Verified in Zalo.Net 1.1.3 (decompiled): the library does not repeat a call. A vote or detail answer without data comes back as an empty poll without an error. `LockPollAsync` can end normally without proof. A `ZaloApiException` without a provider code (HTTP 5xx) does not say whether Zalo acted. Create defaults to several choices and to members adding options.

Suspected: a vote replaces the whole choice and an empty list takes it back; create answers with a real id; a created poll comes back as the account's own `group.poll`.

## Tasks

### 1. Ledger `omni_poll_action` (migration 0067)

| Column | Type |
|:--|:--|
| `organization_id`, `id` | primary key; `id` is also the command's id |
| `channel_account_id`, `conversation_id` | `uuid not null`, foreign keys |
| `poll_seq` | `bigint null`, null for create |
| `client_request_id` | `uuid not null`, unique with organization and member |
| `kind` | 1 vote, 2 end, 3 create |
| `status` | 0 pending, 1 done, 2 refused, 3 blocked, 4 unknown, 5 expired, 6 not started, 7 changed |
| `requested_by_member_id` | foreign key |
| `provider_poll_id` | `bigint null`, set by a create that answered with an id |
| `started_at` | `timestamptz null`: the connector writes it just before the act leaves |
| `created_at`, `updated_at` | `timestamptz not null` |

- Partial unique indexes: one pending vote or end per poll, and one pending create per conversation. The second agent gets `Conflict`.
- `omni_poll` gets `created_by_member_id`, `last_vote_member_id` and `last_vote_at`, all nullable.
- Reservation, command and audit row in one transaction, under the account's advisory lock. The same `client_request_id` returns the stored row and creates nothing. The poll's `version` is checked again under that lock.
- The connector writes `started_at` only while the row is pending, and does not act when that write changes no row.
- Rows older than 90 days are purged through `RetentionSql`, with the legal-hold condition the other purges have.
- Audit: 96 `ChannelPollVoted`, 97 `ChannelPollEnded`, 98 `ChannelPollCreated`, and a refusal by limit or pause as its own row, 99 `ChannelPollActionRefused`, with the refusal code. Ids, kinds and codes only: never the question, an option or the choice.

### 2. Who may

- `omnichannel.conversation.handle`, and assignee or `omnichannel.conversation.assign` (the rule of `MessageActionService`). No new permission node. Acting never assigns the conversation.
- End: `is_own` is true, and the caller created it in Nx or holds assign. A poll made on the phone: only with assign.
- `AgentOutboundAction.Poll = 4`: Group with capability `Polls` only, on the server and in `GroupConversationPolicy.AllowsPoll`.
- Refused, with nothing queued: account not Active, switch off, recalled or blanked message, note mode.

### 3. Limits, on the server, per account

| Act | Limit |
|:--|:--|
| Vote or end | 3 s apart, 6 a minute, 60 in 24 h |
| Create | 60 s apart, one per group in 10 minutes, 10 in 24 h |

- Every row counts except status 6; expired ones too.
- Status 3 pauses all acts of the account by the steps of F2. Three refusals in a row pause as the first step.

### 4. Switch

`NX_CHANNEL_POLL_ACTIONS_ENABLED`, default off. Set without `NX_CHANNEL_POLL_READ_ENABLED`, the Host stops at start and names both variables. It adds `Act = 2` to `ChannelPollFeatures`.

### 5. What every act has in common (connector)

- Kinds: 51 `CreateConversationPoll`, 52 `VoteConversationPoll`, 53 `EndConversationPoll`. Lifetime 120 s.
- One gate per account, shared with the reads of 750, so acts and reads run one after another. An act does not wait for the 3 s spacing of reads.
- A call starts only when its whole timeout still fits before `ExpiresAt`.
- The act runs through `ProviderCall.RunAsync`, exactly once. Afterwards:

| What happened | Status |
|:--|:--|
| Failure before `started_at`, or a proxy tunnel that never opened | 6 not started |
| 429 | 3 blocked, and `ZaloMarkerAccountThrottle.RegisterBlock` |
| `ZaloApiException` with a provider code | 2 refused |
| Everything else: timeout, lost connection, HTTP error, parse error, `OperationCanceledException` | 4 unknown |

- Nothing after `started_at` lets an `OperationCanceledException` out of the handler (F3). No status is ever retried.
- A late clear result may replace 4; it never replaces 1, 2 or 3.

### 6. Vote

Request: client request id, message id, `Version`, chosen positions (at most 50). The Host refuses with `Stale` and the current poll when `Version` differs. It refuses with `Invalid` a position outside the options, a doubled position, several in a single-choice poll, a poll that ended, and one with `options_cut`. The command carries the option ids and what the agent saw.

1. Read the poll. An answer that 750 calls a failure means status 6.
2. If it ended, or the option ids or the account's own choice differ from what the agent saw: write the snapshot, status 7, no vote.
3. `VotePollAsync` with the full list; an empty list takes the choice back.
4. Done when the options in the answer are the known ones and their `Voted` equals the wish. Otherwise read once more if time allows; still not confirmed is 4.
5. Write the snapshot only from an answer that passes the checks of 750, with the time the answer arrived. A vote answer changes counts and choices only; its other fields are defaults. Nx never adds or subtracts a count itself.

### 7. End

Read; already ended is done; not the account's own is refused. `LockPollAsync` once. Read again: only `Closed` is done, otherwise 4.

### 8. Create

Request: client request id, question, options, multiple, anonymous.

- Question 1-300 characters; 2-10 options of 1-120; cleaned and trimmed; no two equal ignoring case.
- Every option of `ZaloPollCreateOptions` is passed: `AllowAddNewOption = false`, `HideVotePreview = false`, `ExpiredTime = 0`.
- An answer without an error is done. An id above 0 is kept in the ledger.
- Nx never makes a message from the answer. The card is the account's own arriving `group.poll`.
- `created_by_member_id` is filled in whichever order the two arrive. The arriving message and the result both lock the conversation row first, or each can miss the other.
- The question and options in the command are overwritten when it finishes and when it expires, also with the connector stopped.
- `SharePollAsync` is never called.

### 9. Expiry

`OmnichannelRoutingWorker` sweeps the ledger 15 s after the lifetime, and `GetChannelPollAction` does the same for its row. Under the row's lock: `started_at` empty becomes 5 (not sent), otherwise 4. The same transaction ends the command, so that it cannot be claimed any more.

### 10. Wire

- `VoteChannelPoll` 0x4112 / reply 0x4113 with the poll when `Stale`; `CreateChannelPoll` 0x4114 / 0x4115; `EndChannelPoll` 0x4116 / 0x4117.
- `GetChannelPollAction` 0x4118 / 0x4119, **asked with the client request id**: after a lost reply the client knows no other. Only the requester gets an answer.
- `ChannelPollActionFinishedEvent` 0x4822, to the requester only: client request id, kind, outcome.
- `ChannelPollWire` gets `CreatedByMemberId`, `LastVoteMemberId`, `LastVoteAtUnixMs` at the end.
- Mutations are sent once. After a lost reply, a reconnect, or 140 s, the client asks with `GetChannelPollAction`.

### 11. Client

- A tap marks an option on the device only. One button sends the whole choice. While an act runs, the controls are off. Do not use `PollVoteState` of 743.
- A changed poll clears a choice that was not sent and says so.
- "Tạo bình chọn" is offered in a customer room only for a group whose platform has `Polls`, with `Act`, an Active account, an allowed member, and not in note mode. The end time is hidden there. Extend the tests of F7, do not remove them.
- An unknown create closes the dialog. The app never sends again with a new id by itself.

{0} is the platform's name in "Pending", "Refused", "Unknown", "Not sent" and "Create notice".

| Place | Vietnamese | English |
|:--|:--|:--|
| Send | Gửi lựa chọn | Send choice |
| Take back | Bỏ lựa chọn | Remove choice |
| Note | Bạn đang bình chọn bằng tài khoản {0} | You are voting as the account {0} |
| Pending | Đang gửi tới {0}… | Sending to {0}… |
| Who voted | {0} đã chọn lúc {1} | {0} chose at {1} |
| Who created | {0} đã tạo từ Nx | {0} created this from Nx |
| Changed | Bình chọn vừa thay đổi. Hãy xem lại rồi gửi. | The poll has just changed. Check it and send again |
| Busy | Đang có người gửi yêu cầu cho bình chọn này. | Somebody is already sending a request for this poll |
| Refused | {0} chưa nhận yêu cầu này. | {0} did not accept this request |
| Unknown | Chưa rõ {0} đã nhận hay chưa. Bấm Làm mới để kiểm tra, đừng gửi lại ngay. | It is not clear whether {0} received this. Refresh to check; do not send again yet |
| Not sent | Chưa gửi được tới {0}. | Not sent to {0} |
| Limit | Tài khoản này đã dùng hết lượt bình chọn lúc này. Hãy thử lại sau. | This account has used up its poll actions for now. Try again later |
| End | Kết thúc bình chọn | End poll |
| End question | Kết thúc bình chọn này? Cả nhóm sẽ không chọn được nữa và không thể mở lại. | End this poll? The group can no longer vote, and it cannot be reopened |
| Too many options | Bình chọn này có quá nhiều phương án. Hãy bình chọn trên điện thoại. | This poll has too many options. Vote on the phone |
| Create notice | Cả nhóm {0} sẽ thấy bình chọn này. | The whole {0} group will see this poll |
| Create done | Đã gửi bình chọn tới nhóm. | The poll was sent to the group |
| Create unknown | Chưa rõ bình chọn đã được tạo hay chưa. Hãy xem trong nhóm trước khi tạo lại. | It is not clear whether the poll was created. Look in the group before creating it again |

After an unknown outcome, the 60 s window of 750 does not hold back the next read of that poll.

### 12. Warning and personal data

- `QrLoginWarningVersion` 3. Add "bình chọn trong nhóm" / "polls in groups" to the list in `Channels_Login_Warning_2`, in both portal resx files. It is shown at the next QR sign-in, not to accounts already connected (F8).
- The export of a member lists the acts of that member: kind, status, time. Erasure keeps the rows, which point to the anonymised member. Update `docs/pdp-compliance.md`.
- Portal: `Audit_Name_96` to `_99`, `Audit_Sentence_96` to `_99`, `AuditText.KnownActions`.

### 13. Tests

1. Vote: the full choice; an empty one; two in a single-choice poll; an old `Version`; a choice changed on the phone means no vote call.
2. An answer without data, a timeout, HTTP 502, `InvalidOperationException` and a stop during the act: one call, status 4, never claimed again, also after a restart.
3. A stop during the first read gives the command back, and the later run votes once.
4. End: a normal return without `Closed` in the next read is not done.
5. Create: all options passed; the same client id twice gives one command; own message before and after the result gives one card with its creator; id 0; question and options are gone after finish and after expiry with the connector stopped.
6. PostgreSQL: two agents at the same moment on one poll, and on two polls at the last free place of a limit; a claim that races the sweep.
7. Rights: unassigned, assigned, assign, read only; end for a poll from Nx and one from the phone; two organizations, asking for another member's act included; direct chat; Facebook.
8. Switch: off makes no command of 51-53; only the act switch set stops the start.
9. Client: ten taps send nothing and one press sends one packet; a lost reply leads to `GetChannelPollAction`, not to a second vote; the texts of refused, unknown and not sent differ.
10. Structure: only the poll handlers call the poll members of `IZaloSessionApi`; `SharePollAsync` and `GetGroupBoardListAsync` appear nowhere in the connector.
11. No question, option or choice in a log line, audit row or push row.

### 14. Left over from 750

`ChannelPollService` takes the poll's 60 s window and one of the account's six reads before it writes the command. If `CreateConnectorCommandAsync` throws, the next presses answer "loaded just now" although nothing was read. Give both back when the insert fails, with a test.

## Constraints

- D9, D14 to D17; a provider action with an unknown outcome is never repeated.
- Wrong: treating every exception as a failure. The agent sends again, and the group gets two polls.
- Wrong: a vote with only the tapped option. Zalo is expected to replace the whole choice.
- Wrong: trusting the end call or an empty vote answer.
- Wrong: a rule for groups only. `ConversationOutboundPolicy` lets everything through in direct chats.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests above exist; each fails when its change is reverted.
- [ ] One press makes at most one act at Zalo; every other call is a read named in tasks 6 and 7.
- [ ] The three wire golden files, `ExpectedBoundedFieldCount`, the round-trip fillers, migration lists, schema snapshot, policy count (one more), audit texts and `GroupOutboundPolicyParityTests` are updated.
- [ ] Both switches are off in every committed file.

## Verification

The commands of 750, then `dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release`.

## Out of scope

Adding options, sharing a poll again, voter names, an end time, one poll in several groups, scheduling, any automatic vote.

## Declared paths

All paths of 750 without `satellites/Nx.Connector.Zalo/Inbound/`, `AGENTS.md` and `.agents/skills/chat-rules/SKILL.md`, and in addition:

- `contracts/Nx.Contracts.Identity/`: the file of `AuditAction`
- `server/Nx.Application/Identity/AuditDetail.cs`, `server/Nx.Application/Retention/RetentionPurgeService.cs`, `server/Nx.Abstractions/Persistence/Retention/IRetentionStore.cs`, `server/Nx.Infrastructure/Persistence/Retention/`
- `server/Nx.Infrastructure/Migrations/Scripts/0067_omni_poll_action.sql`
- `ui/Nx.UI.ViewModels/Workspace/Composer/`, `ui/Nx.UI.ViewModels/Workspace/Rooms/DangerConfirmViewModel.cs`
- `ui/Nx.UI.Components/Views/Composer/ComposerToolbarView.axaml`, `ui/Nx.UI.Components/Views/Composer/ComposerMobileToolsView.axaml`, `ui/Nx.UI.Components/Views/Workspace/CreatePollDialogView.axaml` and its code-behind
- `wasm/Nx.Web.ViewModels/Screens/`, `wasm/Nx.Web/Resources/`, `tests/wasm/Nx.Web.Tests/`
