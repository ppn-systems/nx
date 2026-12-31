// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>Files that no stored message names any more, after a write.</summary>
/// <param name="Withdrawn">Files of messages that were recalled or that an administrator removed: never kept again.</param>
/// <param name="Dropped">Files of rows a short sync dropped: they can be fetched again with their message.</param>
public sealed record ReleasedFiles(IReadOnlyList<Guid> Withdrawn, IReadOnlyList<Guid> Dropped);

/// <summary>
/// Per-account-scope local workspace store (rooms, messages, members, labels, drafts, saved attachments, sync cursors).
/// Image/avatar bytes are never persisted here; they belong to the media disk cache.
/// </summary>
/// <remarks>
/// A store that lives on a device keeps about the newest 400 confirmed messages of a room: once after it is opened it
/// removes older ones, never unconfirmed rows, drafts, sync cursors, room previews or the paths of saved files. So no
/// caller may count on a message older than that being stored. The in-memory store lives as long as the process and
/// loads nothing at the start, so it removes none.
/// </remarks>
public interface ILocalWorkspaceStore : IAsyncDisposable
{
    /// <summary>Gets the scope key this store belongs to.</summary>
    string ScopeKey { get; }

    /// <summary>
    /// Raised after a committed write that left files no stored message names, on the thread that wrote.
    /// </summary>
    event Action<ReleasedFiles>? FilesReleased;

    /// <summary>
    /// Loads all rooms ordered by last activity descending. A stored internal room holds no preview of a message that
    /// this store saw recalled, changed, removed, cleared or expired.
    /// </summary>
    Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default);

    /// <summary>Authoritative room list: upserts all, removes absent rooms together with their dependent rows.</summary>
    Task ReplaceRoomsAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default);

    /// <summary>Call before asking the server for the room list; the result writes that list.</summary>
    IRoomListReplacement BeginRoomListReplacement();

    /// <summary>
    /// Marks each stored internal direct chat as a stranger's or not, by whether its peer is among
    /// <paramref name="friendMemberIds"/>. In one transaction, only that flag of a stored room is written: no room is added,
    /// and nothing else of one changes.
    /// </summary>
    Task SetStrangerFlagsAsync(IReadOnlySet<Guid> friendMemberIds, CancellationToken ct = default);

    /// <summary>
    /// Upserts one room. A stored stranger flag stays: only <see cref="SetStrangerFlagsAsync"/> takes it away.
    /// </summary>
    Task UpsertRoomAsync(ConversationRoomItem room, CancellationToken ct = default);

    /// <summary>Removes a room with its messages, members, sync state, draft and saved paths. Saved files stay.</summary>
    Task RemoveRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Loads the newest <paramref name="limit"/> non-expired messages in ascending <c>room_seq</c>.</summary>
    Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, int limit, CancellationToken ct = default);

    /// <summary>Gets the highest <c>room_seq</c> among the non-expired cached messages of a room (same expiry rule as <see cref="LoadMessagesAsync"/>), or <see langword="null"/> when the room has none.</summary>
    Task<long?> GetHighestRoomSeqAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Removes one message and its saved-attachment path; a missing id is a no-op; never touches the room cursor.</summary>
    Task DeleteMessageAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>
    /// Removes the messages of a room up to <paramref name="upToRoomSeq"/> with their saved-attachment paths, after the
    /// member cleared that history; never touches the room cursor.
    /// </summary>
    Task ClearRoomMessagesAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default);

    /// <summary>Upserts messages by id; a stored row is replaced only when the incoming mod-seq is greater or equal.</summary>
    Task UpsertMessagesAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, CancellationToken ct = default);

    /// <summary>
    /// Puts a newer poll state into a stored message, by <see cref="PollItem.Merge"/>. It touches neither the room cursor
    /// nor the row's expiry, and does nothing for a message that is not stored or asks no poll.
    /// </summary>
    Task UpdatePollAsync(Guid roomId, Guid messageId, PollItem poll, CancellationToken ct = default);

    /// <summary>
    /// Puts a newer state of the poll of a platform's group into a stored message, by <see cref="ChannelPollItem.Merge"/>.
    /// It touches no cursor; a message that is not held, or was recalled, is left alone.
    /// </summary>
    Task UpdateChannelPollAsync(Guid roomId, Guid messageId, ChannelPollItem poll, CancellationToken ct = default);

    /// <summary>
    /// Puts a newer state of a friend request card into a stored message, by <see cref="ChannelFriendInviteItem.Merge"/>.
    /// A message that is not stored, or is no card, is left alone.
    /// </summary>
    Task UpdateFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteItem invite, CancellationToken ct = default);

    /// <summary>
    /// Upserts one pushed message and advances the room cursor in one atomic unit: the cursor moves to
    /// <paramref name="message"/>.<c>ModSeq</c> only when that value is exactly the stored cursor plus one (a gapless
    /// stream, otherwise the next delta sync catches up from the old cursor), never backwards. When the upsert fails
    /// the cursor is untouched; when the cursor write fails the upsert is rolled back. Returns
    /// <see langword="true"/> when the cursor advanced.
    /// </summary>
    Task<bool> UpsertPushedMessageAsync(Guid roomId, StoredMessage message, CancellationToken ct = default);

    /// <summary>
    /// Applies one delta-sync page in one atomic unit: optionally deletes all stored messages of the room, upserts
    /// <paramref name="messages"/> (same rule as <see cref="UpsertMessagesAsync"/>), and, only when
    /// <paramref name="messages"/> is not empty, advances the room cursor to <c>max(stored cursor, highest ModSeq of messages)</c>.
    /// The cursor is the highest mod-seq actually received, never the server head sequence (hidden or expired rows
    /// would otherwise skip a gap). When any step fails nothing is changed.
    /// </summary>
    Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, CancellationToken ct = default);

    /// <summary>
    /// As the other overload, and in the same atomic unit removes what the member no longer sees: the messages up to
    /// <see cref="RoomRemovals.ClearedUpToSeq"/> and the hidden ones, with their saved-attachment paths. A stored reply
    /// to one of them loses the quoted text, and so does, after a clear, a reply to a message that is not stored.
    /// </summary>
    Task ApplyRoomSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, bool replaceRoomMessages, RoomRemovals removals, CancellationToken ct = default);

    /// <summary>Gets the id and <c>room_seq</c> of every cached message of a room whose <c>room_seq</c> is above 0.</summary>
    Task<IReadOnlyDictionary<Guid, long>> GetRoomSeqsAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// Applies one page of a channel conversation sync in one atomic unit and advances the room cursor to
    /// <c>max(stored cursor, <paramref name="cursor"/>)</c>. With <paramref name="replaceRoomMessages"/> (the newest page,
    /// asked for without a cursor) the stored messages whose mod-seq is not above <paramref name="cursor"/> are dropped
    /// first. Otherwise a message older than every stored one is skipped: nothing of it is held, so nothing of it is stale.
    /// </summary>
    Task ApplyConversationSyncAsync(Guid roomId, IReadOnlyList<StoredMessage> messages, long cursor, bool replaceRoomMessages, CancellationToken ct = default);

    /// <summary>Gets the highest known mod-seq of a room, or 0 when unknown.</summary>
    Task<long> GetHighestModSeqAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Loads the members of a room in stored order.</summary>
    Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>Replaces the members of a room. Duplicate ids in the input collapse to the last occurrence, kept at that occurrence's position.</summary>
    Task ReplaceMembersAsync(Guid roomId, IReadOnlyList<ConversationMemberItem> members, CancellationToken ct = default);

    /// <summary>Loads all labels in stored order.</summary>
    Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default);

    /// <summary>Loads the member names this account has learnt on this server.</summary>
    Task<IReadOnlyList<MemberNameEntry>> LoadMemberNamesAsync(CancellationToken ct = default);

    /// <summary>Adds or replaces member names; a name not listed stays, so a member who left keeps theirs.</summary>
    Task SaveMemberNamesAsync(IReadOnlyList<MemberNameEntry> names, CancellationToken ct = default);

    /// <summary>Replaces all labels. Duplicate ids in the input collapse to the last occurrence, kept at that occurrence's position.</summary>
    Task ReplaceLabelsAsync(IReadOnlyList<ConversationLabelItem> labels, CancellationToken ct = default);

    /// <summary>Loads all drafts keyed by room id.</summary>
    Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default);

    /// <summary>Saves a draft; <see langword="null"/>, or blank text without a quote reply, deletes it.</summary>
    Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default);

    /// <summary>Loads the messages only this device holds, lowest <see cref="KeptMessage.Order"/> first.</summary>
    Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default);

    /// <summary>Saves a kept message, replacing the one with the same room and client message id.</summary>
    Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default);

    /// <summary>Deletes a kept message. Removing its room deletes it too.</summary>
    Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default);

    /// <summary>Loads local paths of saved attachments keyed by message id.</summary>
    Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default);

    /// <summary>Records where an attachment was saved locally.</summary>
    Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default);
}

/// <summary>What a room sync says the member no longer sees.</summary>
/// <param name="ClearedUpToSeq">The history is cleared up to this sequence; 0 when never.</param>
/// <param name="HiddenMessageIds">Messages the member hid.</param>
public sealed record RoomRemovals(long ClearedUpToSeq, IReadOnlyList<Guid> HiddenMessageIds)
{
    /// <summary>
    /// The rows held when the sync was asked for. A replace removes only these, so that a row stored while the request
    /// was out stays; <see langword="null"/> replaces every row.
    /// </summary>
    public IReadOnlyList<Guid>? HeldIds { get; init; }
}

/// <summary>The write of a room list that is being loaded; disposing it ends the watch.</summary>
public interface IRoomListReplacement : IDisposable
{
    /// <summary>
    /// As <see cref="ILocalWorkspaceStore.ReplaceRoomsAsync"/>, except that a room removed or upserted since this began
    /// is left as it is: the list is older than that write.
    /// </summary>
    Task ReplaceAsync(IReadOnlyList<ConversationRoomItem> rooms, CancellationToken ct = default);
}
