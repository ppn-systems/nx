# 750 — Show the polls of a Zalo group and read their results on request

> **Type:** feat
> **Scope:** `contracts/omnichannel`, `satellites/connector-zalo`, `server/omnichannel`, `ui/timeline`
> **Depends on:** tasks 1 to 7, 9 and 10 on nothing: start with them. Task 8, the client, needs 743, 744 and 745 on master, because it uses their look and files: do it last, after the coordinator says that they are merged. 751 comes after this.
> **Declared paths:** at the end of this file

## Context

The owner asked on 2026-12-31 that polls in Zalo groups work from Nx (amends D13 and D16; D9, D14, D15 and D17 stay). Today such a poll is an "unsupported" message, and every vote on it is one more.
This prompt shows the poll and reads its counts when an agent asks. Voting, ending and creating are 751.

## Findings

Verified in the repository:

- F1. `ZaloContentClassifier.Classify` sends `group.poll` to `MakeUnsupported`. From history, everything except text and recalls becomes `SkippedHistory`.
- F2. `ZaloInboundMapper.ToPayload` copies `UidFrom` and `DisplayName` into `SenderId`/`SenderName`. On a vote message that person is the voter. The payload is stored in `omni_inbound_event`: 24 hours when processed, 14 days when dead-lettered.
- F3. `ZaloContentShapeLog.Record` returns early for every kind except `Unsupported` and `SkippedHistory`, and does not look inside `params`.
- F4. `InboundPayloadReader` compares `V` with 4. An unknown JSON property is ignored, so an optional field needs no new version.
- F5. The unread count is computed over rows with direction Inbound (`ConversationSummarySqlColumns.MemberReadState`, `InboxFilterSql`). An inbound row always counts.
- F6. Groups produce no push (`CustomerPushSql` filters on Direct) and no routing.
- F7. `MessageAppendSql.UpdateConversationAfterMessage` with `$5` and `$7` false only moves the last sequence and time: no waiting, no reopening.
- F8. `omni_message` rows are never deleted by retention. A recall sets `recalled_at` and keeps the body.
- F9. `PollItem.ViewerMask` is an `int` with one bit per option, and `RefreshShownPollsAsync` acts on `ChatMessageItem.Poll`. A Zalo poll in that property would be refreshed on opening a room, and breaks above 32 options.
- F10. `OmnichannelEventRelay.RelayCommandResultAsync` handles only `BeginLogin` and `LoadOlderHistory`. Commands that nobody claimed are expired by the connector's own claim statement, so a stopped connector never answers.
- F11. `ZaloCommandProcessor` runs commands of one account in parallel, and answers an unknown kind with `unsupported_command`.
- F12. Free: `ConnectorCommandKind` 51-54, opcodes from 0x4110, event 0x4820, `ChannelMessageWire` order 21, `ListChannelAccountsReply` order 3.
- F13. `NX_ZALO_LOG_CONTENT_SHAPES` is documented as deliberately not forwarded (`docs/deploy/secrets-and-variables.md`).
- F14. In `MessageSql`, `MessageColumns` are unqualified. A join with a table that also has `organization_id` or `seq` makes them ambiguous.

Verified in Zalo.Net 1.1.3 (decompiled): `GetPollDetailAsync` returns an empty poll without an error when Zalo sends no data. A field of another type throws `InvalidOperationException`; a non-JSON body can throw `JsonException`.

Suspected, from other projects' code, not from an own account:

- S1. The content has `action` (`create`, `vote`, ...) and `params`, a JSON string with `pollId` and `question`, and no options.
- S2. `create` carries the id.
- S3. `expired_time` is in seconds or milliseconds; the meaning of `num_vote`.
- S4. Whether an ended poll arrives at all.

## Tasks

### 1. Classify (connector)

- New `ZaloContentKind.Poll`, only for a group thread. The thread type is on the message; a direct thread stays unsupported.
- Content may be an object, a JSON string or `ZaloHistoryContent`. `params` may be a string or an object.
- Id: `pollId` or `poll_id`, in `params` first and then in the content, as a number or digit string that fits a positive `long`.
- Question: `params.question` only. Replace control characters (PostgreSQL refuses U+0000), trim, cut to 1000 characters without splitting a surrogate pair.
- `Created` is true only for action `create`.
- No usable id or an empty question: today's path, unchanged.
- From history, only `Created` becomes a poll. Any other action stays `SkippedHistory`: history is applied newest first, and an old vote would otherwise place the card.

### 2. Payload

- `InboundEventPayload` gets a last optional field `Poll` of type `InboundEventPoll(long ProviderPollId, bool Created)`. `V` stays 4. `Text` is the question.
- When `Created` is false, `SenderId` and `SenderName` are empty and `IsSelf` is false. The voter never leaves the connector's memory. `dName` inside `params` and the `msg` template are never read.

### 3. Table `omni_poll` (migration 0066)

| Column | Type |
|:--|:--|
| `organization_id`, `conversation_id`, `seq` | primary key; foreign key to `omni_message` |
| `provider_poll_id` | `bigint not null`, unique with organization and conversation |
| `option_ids` | `bigint[] not null default '{}'` |
| `option_texts`, `option_counts`, `option_chosen` | `text[]`, `int[]`, `boolean[]`, same default |
| `options_cut`, `is_multiple`, `is_anonymous`, `is_result_hidden`, `is_own`, `is_closed`, `is_outdated` | `boolean not null default false` |
| `closes_at`, `refreshed_at` | `timestamptz null` |
| `last_event_at` | `timestamptz not null` |
| `version` | `int not null default 0` |

- A check keeps the four arrays equally long and at most 50.
- Row-level security, policy and grants as the `postgres-and-tenancy` skill says.
- Two AFTER UPDATE triggers, both only when something other than `last_event_at` changed: the deferred `nx_omni_stamp_message_change()`, and a notify of `organization:conversation:seq` on the new channel `nx_omni_poll`.
- One transaction updates an `omni_poll` row at most once (see the change-cursor rule in the `omnichannel` skill).
- No voter, voter id or creator id is stored. `is_own` is `CreatorId` compared with the account's own id.

### 4. Apply (`PostgresInboundMessageStore`)

After the conversation lock, look the poll up by organization, conversation and provider poll id.

- **Known, and the event is the poll's own message again:** today's replay path.
- **Known, any other event:** insert nothing. If the event is newer than `last_event_at`, store that time and set `is_outdated`. Return `Created = false`. Because of the trigger condition, the first vote after a read moves the change cursor and the next 200 do not.
- **Unknown and `Created`:** insert the message and the `omni_poll` row in one transaction, otherwise like any group message.
- **Unknown and not `Created`** (a vote on a poll older than Nx): the same insert, direction Inbound, empty sender, and `UpdateConversationAfterMessage` with `$5` and `$7` false. It leaves one unread mark, no waiting time and no reopening. Do not change the unread statements for it.

`last_event_at` holds Zalo's time and a read holds the server's. A difference of seconds can set or miss `is_outdated`; that is accepted.

### 5. Read on request

Kind 54, `ReadConversationPoll`. Command kinds carry no platform word.

- Starts only when an agent presses the button: never on arrival, on opening a room, on reconnect, or by a timer.
- Host service, in this order: permission `omnichannel.conversation.read`; `FindVisibleAsync`; the message belongs to that conversation; it has a poll; not recalled; body not empty; Group; capability `Polls`; switch on; account Active.
- Limits: one command per poll in 60 s and six per account in a minute, kept in memory like `ConversationHistoryService`. Inside the window the stored state is the answer.
- Command lifetime 60 s. The request holds the provider poll id, conversation id and sequence only.
- Connector: a gate per account, so reads wait for their turn instead of failing, at least 3 s apart, never past `ExpiresAt` minus one call timeout. Use `ProviderCall.ReadAsync` and the shared `ZaloMarkerAccountThrottle`.
- Failures: the exceptions of `ZaloHistoryCommandHandler` plus `InvalidOperationException`, `FormatException`, `OverflowException` and `JsonException`.
- **These answers are failures, and nothing is written:** no options, another poll id, an option id of 0 or below, or the same option id twice.
- Store at most 50 options. Clean and cut each text to 300 like the question. A negative count becomes 0.
- `expired_time`: 0 or below is none; below 100,000,000,000 it is seconds; otherwise milliseconds; out of range is none.
- `IOmniPollStore.ApplySnapshotAsync` refuses a recalled or blanked message and a snapshot older than `refreshed_at`. `refreshed_at` is the time the read started. `is_outdated` becomes `last_event_at > refreshed_at`. `version` rises by one on every applied read.
- The command result holds a code only: `ok`, `throttled`, `failed`.

### 6. Capability and switch

- `ChannelCapabilities.Polls`: true for Zalo personal, false for the Facebook Page and for `Unsupported`.
- Host variable `NX_CHANNEL_POLL_READ_ENABLED`, default off, parsed strictly like `ChannelFriendRequestSettings`.
- `ListChannelAccountsReply` order 3: `ChannelPollFeatures : byte` with `None = 0`, `Read = 1`. The client keeps it in `ChannelAccountRegistry`; without `Read` there is no button.

### 7. Wire

- `ChannelPollWire`, `ChannelMessageWire` order 21: `HasPoll`, `Options`, `Counts`, `Chosen`, `OptionsCut`, `Multiple`, `Anonymous`, `ResultHidden`, `IsOwn`, `IsClosed`, `IsOutdated`, `ClosesAtUnixMs`, `RefreshedAtUnixMs`, `Version`. A recalled message is sent with `HasPoll` false.
- `RefreshChannelPoll` 0x4110 (`ConversationId`, `MessageId`) and `RefreshChannelPollReply` 0x4111 (`Status`, `CommandId`, `Poll`). A `CommandId` means that a read is on its way. Too soon is `Ok` with the stored poll and no command; the account limit is `RateLimited`; an account that is not Active or a switch that is off is `Unavailable`.
- `ChannelPollChangedEvent` 0x4820 (`ConversationId`, `MessageId`, `Poll`), from the relay on `nx_omni_poll`, through `ConversationAudienceFanOut`, for inbound and outbound rows alike.
- `ChannelPollReadFinishedEvent` 0x4821 (`CommandId`, outcome), to the requester only, from the command result, as for older history.
- The provider poll id and option ids never go to a client. Never publish `ChannelMessageEvent` for a changed poll: clients count it as unread.

### 8. Client

- Own model `ChannelPollItem` in a new property `ChannelPoll` of `ChatMessageItem`, own `ChannelPollCardViewModel` and `ChannelPollCardView`. Reuse the theme keys and row look of 743. Do not use `PollItem`, `PollCardViewModel` or `PollVoteState`.
- An event with an older `Version` never replaces a newer one. With an equal `Version`, take the newer `IsOutdated`.
- The event changes a message that is held and never moves the sync cursor. The new method of the local store goes through `CustomerStoreGate` and asks `Holds(roomId)`. Both local stores keep the property, and payloads written before this change still load.
- Edit, forward and quote are off, wherever `Poll is null` is asked today: `MessageActionPolicy`, `MessageForwarder`. On the server, `OutboundMessageRules.IsQuotable` refuses it.
- The button is off while a read runs and comes back when the event arrives, or after 75 s with the "failed" text, because a stopped connector never answers (F10).
- Show 10 options, then "Xem thêm". The bar is the option's count divided by the sum of the counts. No voter count and no list of voters.

{0} in the title, "hidden" and "failed" texts is the platform's name from `ChannelPresentation`, so the texts name no platform.

| Place | Vietnamese | English |
|:--|:--|:--|
| Title | Bình chọn trong nhóm {0} | Poll in the {0} group |
| Not read yet | Chưa tải các phương án | Options not loaded yet |
| Button | Xem kết quả / Làm mới | Show results / Refresh |
| Time | Cập nhật lúc {0} | Updated at {0} |
| Outdated | Có thay đổi mới, bấm Làm mới để xem | Something changed. Refresh to see it |
| Count | {0} lượt chọn | {0} votes |
| Own mark | Lựa chọn của tài khoản | This account's choice |
| Hidden | {0} đang ẩn kết quả của bình chọn này | {0} hides the results of this poll |
| Cut | Chỉ hiện 50 phương án đầu | Only the first 50 options are shown |
| Ended | Đã kết thúc | Ended |
| Failed | Chưa tải được kết quả từ {0}. Hãy thử lại sau. | The results could not be loaded from {0}. Try again later |
| Too soon | Vừa tải xong, thử lại sau ít phút | Loaded just now. Try again in a few minutes |

### 9. Personal data

- `BlankInboundMessages` empties the four arrays of the same messages in the same statement. `provider_poll_id` stays, so a later vote does not bring the poll back.
- The export of a group sender includes the option texts of that person's polls. Anonymisation needs nothing more: `omni_poll` holds no person.
- `docs/pdp-compliance.md`: what is kept, why, for how long (as long as the message), and that no voter is stored.

### 10. Shape log

- For kind `Poll`, record the action and the property names of the content and of `params`, through the same `SafeToken` filter. Never a value.
- Forward `NX_ZALO_LOG_CONTENT_SHAPES` like the two switches in `DeploymentConfigParityTests.ZaloFeatureSwitch_IsForwardedToConnector_AndDefaultsToOff`, add it to that theory, and correct the sentence in the docs page (F13).

### 11. Owner texts

Write the steps "After 750" of "What the owner tries on a real account" in plain Vietnamese into `docs/deploy/secrets-and-variables.md`, beside the new variable, and name them in the PR.

Put in the texts of "Texts for AGENTS.md and the skills", except the lines marked [751].

### 12. Tests

1. Classifier: each shape of content, `params` and id; an id above `long`; U+0000 and a surrogate pair at the cut; a direct thread; `create` and `vote` from history.
2. Payload of a vote: the serialized JSON contains neither the voter's id nor name, also in an anonymous poll.
3. PostgreSQL: create and three votes give one message, one unread mark, no push row and one move of the change cursor. A vote first and then the create give one message without a sender. A replay of the create marks nothing outdated.
4. The same provider poll id in two organizations and in two conversations, as `nx_runtime`.
5. A vote that arrives between the start of a read and its snapshot leaves the poll outdated.
6. Connector: an empty answer, another poll id and `InvalidOperationException` each end as `failed`, and the stored options stay. Two reads of one account both answer. A 429 stops the account's other reads.
7. Host: no command when the switch is off, in a direct chat, on Facebook, with an account that is not Active, for a hidden conversation, for a recalled message, or for a second press within 60 s.
8. Relay: the event reaches those who see the conversation and nobody else, and unread does not move.
9. Client: opening a room with 50 polls and a reconnect send nothing. The button returns after 75 s without an answer. A withheld room stores nothing.
10. Recall and erasure, each followed by a vote: no new card and no options. Export of a group sender.
11. No question, option, name or poll id in a log line of the connector or the Host.

## Constraints

- D9, D15, D16, D17. No platform is named outside the places the guards allow; types under `server/Nx.Host/Omnichannel` and `server/Nx.Infrastructure/Omnichannel` carry no platform word (`InboundNeutralityGuardTests`).
- Wrong: each vote as a message. In a group of 200 that is an unread mark per tap.
- Wrong: storing an empty answer. A failed read would erase the options.
- Wrong: deleting the poll row at a recall. The next vote brings the question back.
- Wrong: raising `WireProtocol.Version`. An older app cannot read the new message shape, so Host and apps are released together.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests above exist; each fails when its change is reverted.
- [ ] With the switch unset no command of kind 54 is written, and the card shows the question without a button.
- [ ] `wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt`, the fillers of `PacketRoundTripTests`, the migration lists, the schema snapshot and the policy count (one more than before) are updated. `c2s-bounds.v1.txt` does not change: the new request holds ids only.
- [ ] `Nx.Architecture.Tests` is green.

## Verification

```bash
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release
dotnet test tests/socket/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
```

Then the AOT publish of the Host and the Zalo connector. No test or tool talks to Zalo.

## Out of scope

Voting, ending, creating (751); voter names; polls in the portal; Zalo OA; forwarding or quoting a poll.

## Texts for AGENTS.md and the skills

**`AGENTS.md`, D13.** Replace "reminders that notify the room at their time and polls, both in internal rooms only (amended 2026-12-24)." with:
> reminders that notify the room at their time and polls, both in internal rooms only; the polls of a Zalo group stand under D16 (amended 2026-12-24 and 2026-12-31).

**`AGENTS.md`, D16**, whole text:
> - **D16 Zalo personal scope (owner decision 2026-12-20, amended 2026-12-31).** Four additional features are allowed: group chat in groups the account already belongs to, the polls of those groups (see, vote, create, end), manual friend requests and find-by-phone, and conversation pin/mute/labels sync. Each of them is its own later prompt, always agent-initiated and rate-limited per account. Forbidden: bulk or marketing messaging, bots and auto-replies, automatic votes and polls, contact-list scraping, bulk phone-lookup sweeps, group administration. The exact wording and limits are in the `omnichannel` skill; read it before any Zalo work, because these features carry account-ban risk and personal-data exposure.

**`omnichannel/SKILL.md`.** Add the amendment date to the heading. New bullet after "Zalo group chat":
> - Polls of a Zalo group the account already belongs to: see them, vote, create, and end the account's own. One poll and one group per agent action, limits enforced on the server, an audit row with ids only. Who voted is never stored or shown.

"Still forbidden" becomes:
> Still forbidden: bulk or marketing messaging, bots and auto-replies, automatic votes, one poll sent to several groups, contact-list scraping or import from the phone book, bulk phone-lookup sweeps, and group administration (create, rename, add or remove members, change roles).

**`reference/zalo-personal.md`**, new section:
> ## Polls of a group
>
> - A `group.poll` message carries the question and the poll's id, not the options. Every vote is another `group.poll`: a known poll never makes a second row or unread mark.
> - The sender of a vote message is the voter. The connector drops the id and the name before anything is stored.
> - Results are read only when an agent asks: one read per poll in 60 s, six per account in a minute.
> - An answer without options is a failed read: the library returns an empty poll, not an error, when Zalo sends no data.
> - Host switches, off until the owner verified them on a real account: `NX_CHANNEL_POLL_READ_ENABLED`, `NX_CHANNEL_POLL_ACTIONS_ENABLED`.
> - [751] Per account: votes and ends 3 s apart, 6 a minute, 60 a day; new polls 60 s apart, one per group in 10 minutes, 10 a day.
> - [751] A vote sends the whole choice. The poll is read first, and nothing is sent when it differs from what the agent saw.
> - [751] Only a provider error code is a refusal. A timeout, an HTTP error or a parse error after the call left is unknown and never repeated. An end counts only when a read says the poll is closed.
> - Never used: `SharePollAsync`, `GetGroupBoardListAsync`, the voters of a poll's detail.

**`chat-rules/SKILL.md`, Polls.** Replace the first sentence of the first bullet with:
> A poll of Nx is a message with a `poll` row; internal rooms only. A poll of a Zalo group is another thing: an `omni_poll` row that mirrors Zalo (see `omnichannel`).

## What the owner tries on a real account

Use a test group, a second person, and an account that may be lost.

**After 750**
1. With `NX_ZALO_LOG_CONTENT_SHAPES=1`, the second person creates a poll on the phone, votes, changes the vote, takes it back, adds an option and ends it. Send the log lines; they hold field names only.
2. In Nx there is one card and one unread mark, and the votes add no message.
3. Turn reading on and compare options, counts and own choice with the phone. Repeat for an anonymous poll, one with hidden results, one with an end time, and an ended one.
4. Recall a poll and vote again: the card does not come back.

**After 751** (not part of this prompt)
5. Vote, change, choose two, take back; compare with the phone each time.
6. Vote on the phone, then in Nx without refreshing: Nx says the poll changed and sends nothing.
7. Create one poll in Nx: exactly one on the phone and one card in Nx.
8. End it in Nx and check on the phone that nobody can vote.
9. Watch the account for a day for any warning from Zalo.

**Unproven until then**
- S1 to S4.
- That a vote replaces the whole choice and an empty list is accepted.
- What a vote answers in an anonymous poll. If the own choice is missing there, votes show as "chưa rõ".
- Whether a created poll comes back as a message. If not, it exists in Zalo but has no card in Nx.
- What Zalo answers for a group the account left. Nx shows the neutral text.
- Who may end a poll, Zalo's own length limits, and how often is safe.

## Declared paths

A folder means the files of it that this task needs.

- `contracts/Nx.Contracts.Omnichannel/`
- `satellites/Nx.Connector.Zalo/`: `Program.cs`, `Inbound/`, `Commands/`, `Internal/Logging.cs`, `Runtime/ZaloClientFactory.cs`
- `server/Nx.Domain/Omnichannel/`, `server/Nx.Abstractions/Omnichannel/`, `server/Nx.Abstractions/Persistence/Omnichannel/`, `server/Nx.Abstractions/Persistence/DataSubjects/`
- `server/Nx.Application/Omnichannel/`, `server/Nx.Application/Identity/DataSubjectExportBuilder.cs`, `server/Nx.Application/Identity/GroupSenderExportWriter.cs`
- `server/Nx.Infrastructure/Omnichannel/`, `server/Nx.Infrastructure/Persistence/Omnichannel/`, `server/Nx.Infrastructure/Persistence/DataSubjects/`, `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs`, `server/Nx.Infrastructure/Migrations/Scripts/0066_omni_poll.sql`
- `server/Nx.Handlers/Omnichannel/`, `server/Nx.Handlers/Realtime/`, `server/Nx.Handlers/Internal/OmnichannelWireMapper.cs`
- `server/Nx.Host/Omnichannel/`, `server/Nx.Host/Composition/`, `server/Nx.Host/Configuration/HostOptions.cs`, `server/Nx.Host/Startup.cs`
- `socket/Nx.Socket/`, `app/Nx.Shell/Services/`
- `ui/Nx.UI.Core/`: `Abstractions/`, `Channels/`, `Models/`, `Localization/LocalizationService.Strings.cs`, `Resources/Strings.resx`, `Resources/Strings.en.resx`
- `ui/Nx.UI.Storage/LocalStore/`, `ui/Nx.UI.ViewModels/Workspace/Timeline/`, `ui/Nx.UI.Components/Views/Timeline/`, `ui/Nx.UI.Showcase/`
- `deploy/.env.example`, `deploy/docker-compose.yml`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/secrets-and-variables.md`
- `AGENTS.md`, `.agents/skills/omnichannel/`, `.agents/skills/chat-rules/SKILL.md`, `docs/pdp-compliance.md`
- `tests/contracts/Nx.Contracts.Tests/`, `tests/satellites/`, `tests/server/`, `tests/socket/Nx.Socket.Tests/`, `tests/app/Nx.UI.Tests/`, `tests/architecture/Nx.Architecture.Tests/`
