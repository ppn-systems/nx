# Zalo personal: limits, forbidden calls, library behaviour

The scope itself is the owner decision in `SKILL.md`. This page is what an implementer needs on top of it. `Zalo.Net` is a separate repository and its source is not in this checkout; the pinned version is in `Directory.Packages.props`. Statements about the library below come from Nx's own experience with it. Confirm them against the wrapper and its tests before you depend on one, and say in the PR what you could not confirm.

## Limits are safety measures, not tuning knobs

- Friend requests and phone lookups have a per-account daily cap and a per-contact cooldown (`ChannelFriendRequestSettings`, `ChannelFriendRequestPolicy`). Do not raise the maximum, remove the cooldown or add a bypass. One target per agent action; no screen or packet accepts a list. Every lookup, request and withdrawal writes an audit row in the reservation transaction, and a refusal by cap, cooldown or pause writes one with the refusal code. Those rows hold ids and codes only; never put a phone number, provider user id, name or greeting in them.
- Accounting fails closed: a command that expired or failed still counts against cap and cooldown, and an undo refunds nothing.
- After a block-like provider error the account pauses with a growing back-off.
- Outbound sends are sequential per account with a minimum interval; accounts do not delay each other.
- History backfill after a reconnect is bounded in age and count.
- Each built feature has a variable that turns it off (rule and date: `SKILL.md`): friend requests and polls on the Host, conversation marker sync and on-demand history load on the connector (`ZaloConnectorOptions`).
- The permission to send friend requests is explicit-only: no wildcard grants it.

Marker sync is implemented as pin, mute and manual unread behind a process-wide connector switch. The owner decision says "labels". Treat the difference as an open point for the owner, not as permission to widen either side.

## Friend requests the account receives

- The card is a message of the conversation (`omni_friend_invite` beside `omni_message`, without provider ids). It is neither the first stored message nor something the customer wrote.
- An answer leaves at most once: the ledger notes that it is about to leave, one account answers one at a time and at least 3 s apart, at most 300 in 24 hours, and a card waits 10 minutes after an unknown or refused answer and takes 3 attempts in 24 hours (`ChannelFriendInvitePolicy`). A throttle pauses the account like the other friend calls; so do three refusals in a row for an unknown reason.
- Only the two friend code paths name the accept and reject calls: the session seam and `ZaloFriendAnswerCommandHandler`. No inbound, runtime or timer code starts an answer.
- Permission: `omnichannel.conversation.handle`, and the caller is the assignee, may assign, or nobody is assigned.
- Switch: `NX_CHANNEL_FRIEND_ANSWER_ENABLED` on the Host, on unless set to `0` or `false`. Showing requests has no switch. This one is on by default because the owner asked for the feature (2026-12-31); it is the exception to the rule above.
- Not verified on a real account: the shape and order of the friend events, whether a request carries a control id or a time, whether Zalo sends an event again, the notice sent after an acceptance (assumed: a `chat.ecard` from sender `0`), whether a stranger's profile can be read, and what the accept and reject calls answer on refusal.

## The phone number

A looked-up phone number may exist in exactly one place: the request payload of the pending find command, and it is overwritten when the command completes or expires. Never in a log, the friend-request table, a reply, an audit row, a notification, or another session's event. The reply to a lookup carries a request id only. Tests in `tests/server/Nx.Application.Tests` and `tests/server/Nx.Host.Tests` cover each of these; add the same kind of test for any new path the number could take.

## Seam and guard rules

All provider calls go through the fakeable seams under `satellites/Nx.Connector.Zalo/Api/` (such as `ZaloSessionApi`, `ZaloMarkerApi`, and the operation-specific seams) and `satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs` (`IZaloClientFactory`) so that tests can fake them. Do not reach around the seams into `ZaloWebClient` from handlers, inbound, or runtime code.

- `ZaloFriendRequestStructureTests` enforces that friend request answers are started by an agent's command only, that one `ZaloFriendTurns` instance exists, that friend request service/packets take one target at a time, and that no phone number is passed to a logger.
- `GroupParticipantsStructureTests` enforces that group/profile `ZaloWebClient` calls stay inside `satellites/Nx.Connector.Zalo/Api/` and that no group member names are logged.
- `ZaloPollStructureTests` enforces that only the poll and workspace operation command handlers call poll seam methods.

## Library behaviour (`Zalo.Net` 1.1.5)

- The reconnect loop returns normally on an authentication error, an expired session or a duplicate connection. The reason arrives only through the status event.
- The listener replays recent history on every reconnect and from time to time. Duplicates are normal.
- One live listener per Zalo account, globally: a second one kicks the first. Never loop a re-login automatically.
- Pending session material can be read once: encrypt and store it in the same flow. It is equivalent to a password.
- A quoted send returns no client message id; it is filled in from the account's own echo, and until then the message cannot be quoted, reacted to or recalled.
- `Zalo.Net` 1.1.5 adds realtime WebSocket events (`MessageUndone`, `ReactionReceived`, `TypingReceived`, `ReceiptReceived`, `ConversationSyncReceived`, `GroupEventReceived`, `SyncEventReceived`, `VoipEventReceived`), `ZaloLocationParser`, `SendVoiceAsync`, `SendOriginalPhotoAsync`, `ZaloPrivacyOptions` (configured with `BlockSeen = true` so seen markers are only sent explicitly), and `LogoutAsync` (password login is not used; Nx connects Zalo personal accounts by QR login only).
- The provider error codes mapped in `ZaloFriendErrorMap` and the refusal behaviour of undo were not verified on a real account. Do not build logic that depends on them being right.

## Groups

- Receive and reply only in groups the account is already in. Groups are never auto-distributed and produce no push.
- The participants list is derived from senders of stored group messages. It is not the provider's roster, and it is never persisted or logged by clients.
- Seen is sent to the provider only when the assignee's read position passes an inbound message, never on receipt and never for a supervisor who is only browsing.

## Polls of a group

- A `group.poll` message carries the question and the poll's id, not the options. Every vote is another `group.poll`: a known poll never makes a second row or unread mark.
- The sender of a vote message is the voter. The connector drops the id and the name before anything is stored.
- Results are read only when an agent asks: one read per poll in 60 s, six per account in a minute.
- An answer without options is a failed read: the library returns an empty poll, not an error, when Zalo sends no data.
- Host switches: `NX_CHANNEL_POLL_READ_ENABLED`, `NX_CHANNEL_POLL_ACTIONS_ENABLED`.
- A vote, end or create leaves at most once: the ledger notes that it is about to leave, and an unknown outcome is never repeated. Acts and reads of one account run one after another.
- Never used: password login, the voters of a poll's detail.

## Personal data

Group senders are covered by export and anonymisation (see `identity-and-privacy`). A new stored field that holds a sender name, a phone number or a provider user id needs the same coverage and the same log and audit tests.
