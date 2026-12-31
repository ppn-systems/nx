// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// Isolated per-scope in-memory cache: the owner of its parts, with the operations that cross them. It holds no state
/// of its own. A room counts as loaded only after <see cref="SetRoomMessages"/>; pushes before that only accumulate
/// pending rows.
/// </summary>
internal sealed class RoomStateCache
{
    private readonly KeptMessages _kept = new();
    private readonly RoomTimelines _timelines;

    public RoomStateCache()
        => _timelines = new RoomTimelines(_kept) { DisappearingSecondsOf = roomId => this.FindRoom(roomId)?.DisappearingSeconds ?? 0 };

    /// <inheritdoc cref="RoomTimelines.NextEndChanged" />
    public event Action? NextEndChanged
    {
        add => _timelines.NextEndChanged += value;
        remove => _timelines.NextEndChanged -= value;
    }

    /// <inheritdoc cref="RoomTimelines.NextEnd" />
    public DateTimeOffset? NextEnd => _timelines.NextEnd;

    /// <inheritdoc cref="RoomTimelines.TakeEnded" />
    public IReadOnlyList<ChatMessageItem> TakeEnded() => _timelines.TakeEnded();

    /// <inheritdoc cref="RoomTimelines.HasEnded" />
    public bool HasEnded(Guid objectId) => _timelines.HasEnded(objectId);

    /// <inheritdoc cref="RoomTimelines.IsOver" />
    public bool IsOver(Guid messageId) => _timelines.IsOver(messageId);

    /// <inheritdoc cref="RoomTimelines.RemovedFileOf" />
    public RemovedFileKind RemovedFileOf(Guid messageId) => _timelines.RemovedFileOf(messageId);

    /// <inheritdoc cref="RoomTimelines.NoteRecalled" />
    public void NoteRecalled(IReadOnlyList<ChatMessageItem> rows) => _timelines.NoteRecalled(rows);

    /// <summary>Puts the sender's current name on a message; set when the session looks names up.</summary>
    public Func<ChatMessageItem, ChatMessageItem>? Name { get; set; }

    public RoomList RoomList { get; } = new();

    public RoomSideSets SideSets { get; } = new();

    /// <inheritdoc cref="KeptMessages.Time" />
    public TimeProvider Time
    {
        get => _kept.Time;
        set => _kept.Time = value;
    }

    /// <inheritdoc cref="KeptMessages.Held" />
    public event Action<KeptMessage>? Held
    {
        add => _kept.Held += value;
        remove => _kept.Held -= value;
    }

    /// <inheritdoc cref="KeptMessages.Released" />
    public event Action<KeptMessage>? Released
    {
        add => _kept.Released += value;
        remove => _kept.Released -= value;
    }

    /// <inheritdoc cref="KeptMessages.Entries" />
    public IReadOnlyList<KeptMessage> KeptEntries => _kept.Entries;

    public IReadOnlyList<ConversationRoomItem> Rooms => this.RoomList.Rooms;

    public IReadOnlyList<ConversationMemberItem> ActiveMembers => this.SideSets.ActiveMembers;

    public IReadOnlyList<QuickReplyTemplate> QuickReplies => this.SideSets.QuickReplies;

    public IReadOnlySet<Guid> ManuallyLoadedAttachments => this.SideSets.ManuallyLoadedAttachments;

    public IReadOnlySet<Guid> StarredMessages => this.SideSets.StarredMessages;

    public bool TryGetSavedAttachmentPath(Guid messageId, out string? localPath)
        => this.SideSets.TryGetSavedAttachmentPath(messageId, out localPath);

    public void LoadSavedAttachmentPaths(IReadOnlyDictionary<Guid, string> paths) => this.SideSets.LoadSavedAttachmentPaths(paths);

    public void ReplaceMetadata(
        IReadOnlyList<ConversationRoomItem> rooms,
        IReadOnlyList<QuickReplyTemplate> quickReplies)
    {
        this.RoomList.Replace(rooms);
        this.SideSets.ReplaceQuickReplies(quickReplies);
    }

    public void ReplaceQuickReplies(IReadOnlyList<QuickReplyTemplate> quickReplies) => this.SideSets.ReplaceQuickReplies(quickReplies);

    public void SetActiveMembers(IReadOnlyList<ConversationMemberItem> members) => this.SideSets.SetActiveMembers(members);

    public void MarkAttachmentLoaded(Guid messageId) => this.SideSets.MarkAttachmentLoaded(messageId);

    public bool ToggleMessageStarred(Guid messageId) => this.SideSets.ToggleMessageStarred(messageId);

    public RoomReload BeginReload() => this.RoomList.BeginReload();

    public IReadOnlyList<ConversationRoomItem> Reconcile(IReadOnlyList<ConversationRoomItem> rooms, RoomReload reload)
        => this.RoomList.Reconcile(rooms, reload);

    public IReadOnlyList<(ConversationRoomItem? Before, ConversationRoomItem After)> ApplySyncedRooms(IReadOnlyList<ConversationRoomItem> fresh)
        => this.RoomList.ApplySyncedRooms(fresh);

    public void InsertRoom(int index, ConversationRoomItem room) => this.RoomList.InsertRoom(index, room);

    public ConversationRoomItem? FindRoom(Guid roomId) => this.RoomList.FindRoom(roomId);

    public void UpdateRoom(ConversationRoomItem updated) => this.RoomList.UpdateRoom(updated);

    public void UpsertRoom(ConversationRoomItem room) => this.RoomList.UpsertRoom(room);

    public bool UpdateRoomReadState(Guid roomId, long lastReadSeq, int mentionCount)
        => this.RoomList.UpdateRoomReadState(roomId, lastReadSeq, mentionCount);

    /// <inheritdoc cref="RoomList.ApplyHistoryFacts" />
    public bool ApplyHistoryFacts(ConversationRoomItem facts) => this.RoomList.ApplyHistoryFacts(facts);

    /// <inheritdoc cref="RoomTimelines.BlankQuotes" />
    public bool BlankQuotes(Guid roomId, IReadOnlySet<Guid> gone, long upToSeq) => _timelines.BlankQuotes(roomId, gone, upToSeq);

    public void RemoveRoom(Guid roomId)
    {
        this.RoomList.Remove(roomId);
        _timelines.Remove(roomId);
    }

    /// <inheritdoc cref="RoomTimelines.Remove" />
    public void RemoveTimeline(Guid roomId) => _timelines.Remove(roomId);

    public void ClearMessages(Guid openRoomId) => _timelines.ClearMessages(openRoomId);

    public void ForgetMessages(Guid roomId) => _timelines.ForgetMessages(roomId);

    public IReadOnlyList<ChatMessageItem> CopyMessages(Guid roomId) => _timelines.CopyMessages(roomId);

    /// <inheritdoc cref="RoomTimelines.ApplyReloadedMessages" />
    public int ApplyReloadedMessages(
        Guid roomId,
        IReadOnlyList<ChatMessageItem> held,
        IReadOnlyList<ChatMessageItem> loaded,
        bool keepOlder,
        bool keepNewer,
        bool keepAll,
        IReadOnlyList<ChatMessageItem>? changes)
        => _timelines.ApplyReloadedMessages(roomId, this.Named(held), this.Named(loaded), keepOlder, keepNewer, keepAll, changes is null ? null : this.Named(changes));

    public RoomLoad BeginLoad(Guid roomId) => _timelines.BeginLoad(roomId);

    public bool HasLoadedMessages(Guid roomId) => _timelines.HasLoadedMessages(roomId);

    public void SetRoomMessages(Guid roomId, IReadOnlyList<ChatMessageItem> messages) => _timelines.SetRoomMessages(roomId, this.Named(messages));

    public bool TryGetRoomMessages(Guid roomId, out List<ChatMessageItem>? messages) => _timelines.TryGetRoomMessages(roomId, out messages);

    public bool PrependOlderMessages(Guid roomId, IReadOnlyList<ChatMessageItem> older) => _timelines.PrependOlderMessages(roomId, this.Named(older));

    /// <inheritdoc cref="RoomTimelines.FindCoverage" />
    public RoomCoverage? FindCoverage(Guid roomId) => _timelines.FindCoverage(roomId);

    /// <inheritdoc cref="RoomTimelines.OldestSeq" />
    public long? OldestSeq(Guid roomId) => _timelines.OldestSeq(roomId);

    /// <inheritdoc cref="RoomTimelines.ReachStart" />
    public void ReachStart(Guid roomId) => _timelines.ReachStart(roomId);

    /// <inheritdoc cref="RoomTimelines.AddHistory" />
    public bool AddHistory(Guid roomId, IReadOnlyList<ChatMessageItem> rows, long from, long before)
        => _timelines.AddHistory(roomId, this.Named(rows), from, before);

    private IReadOnlyList<ChatMessageItem> Named(IReadOnlyList<ChatMessageItem> messages)
        => this.Name is { } name ? [.. messages.Select(name)] : messages;

    /// <summary>Names changed: renames the held rows and the list previews. Returns the rooms that changed.</summary>
    public IReadOnlyList<Guid> ApplyMemberNames()
        => this.Name is { } name ? [.. _timelines.Rename(name).Union(this.RoomList.RenameSenders())] : [];

    /// <summary>Shows a newer state of a held message's poll; false when nothing held changed.</summary>
    public bool UpdateMessagePoll(Guid roomId, Guid messageId, PollItem poll)
        => _timelines.UpdateMessagePoll(roomId, messageId, poll);

    /// <summary>Shows a newer state of a held message's platform poll; false when nothing held changed.</summary>
    public bool UpdateMessageChannelPoll(Guid roomId, Guid messageId, ChannelPollItem poll)
        => _timelines.UpdateMessageChannelPoll(roomId, messageId, poll);

    /// <summary>Whether a held friend request card of the room is not closed yet.</summary>
    public bool HasOpenFriendInvite(Guid roomId) => _timelines.HasOpenFriendInvite(roomId);

    /// <summary>Shows a newer state of a held message's friend request card; false when nothing held changed.</summary>
    public bool UpdateMessageFriendInvite(Guid roomId, Guid messageId, ChannelFriendInviteItem invite)
        => _timelines.UpdateMessageFriendInvite(roomId, messageId, invite);

    public void UpdateMessageReactions(Guid roomId, Guid messageId, IReadOnlyList<ReactionSummaryItem> updated)
        => _timelines.UpdateMessageReactions(roomId, messageId, updated);

    /// <summary>A held message disappears when the stored one of its room would.</summary>
    public ChatMessageItem? Settle(OutgoingMessage message, ChatMessageItem result)
        => _timelines.Settle(message, result, this.FindRoom(message.RoomId)?.DisappearingSeconds ?? 0);

    public void Restore(IReadOnlyList<KeptMessage> kept) => _timelines.Restore(kept);

    public bool TryBeginSendAgain(Guid clientMessageId, out OutgoingMessage? message)
        => _timelines.TryBeginSendAgain(clientMessageId, out message);

    public bool IsKept(Guid clientMessageId) => _kept.Contains(clientMessageId);

    public bool HasKept(Guid roomId) => _kept.HasAny(roomId);

    public Guid KeptRoomOf(Guid clientMessageId) => _kept.RoomOf(clientMessageId);

    public IReadOnlyList<Guid> ClearUpTo(Guid roomId, long upToSeq) => _timelines.ClearUpTo(roomId, upToSeq);

    /// <summary>
    /// After rows of a room ended: a list row that previews one of them shows what is left, and an ended pinned
    /// message leaves the room.
    /// </summary>
    /// <returns>The room when its pinned message went.</returns>
    public ConversationRoomItem? ForgetEnded(Guid roomId, IReadOnlyList<ChatMessageItem> ended, LocalizationService loc)
    {
        if (this.FindRoom(roomId) is not { } room)
        {
            return null;
        }

        if (room.LastMessageSeq > 0 && ended.Any(m => m.RoomSeq == room.LastMessageSeq))
        {
            ChatMessageItem? left = _timelines.TryGetRoomMessages(roomId, out List<ChatMessageItem>? list)
                && _timelines.HasLoadedMessages(roomId) ? list!.FindLast(static m => !m.IsSystem) : null;
            this.RoomList.ShowLastMessage(roomId, room.LastMessageSeq, left, loc);
            room = this.FindRoom(roomId)!;
        }

        if (room.PinnedMessageId is not { } pinned || !ended.Any(m => m.MessageId == pinned))
        {
            return null;
        }

        ConversationRoomItem unpinned = room with { PinnedMessageId = null, PinnedMessagePreview = null };
        this.UpdateRoom(unpinned);
        return unpinned;
    }

    public bool RemoveMessageLocal(Guid roomId, Guid messageId, LocalizationService loc)
    {
        long removedSeq = _timelines.TryGetRoomMessages(roomId, out List<ChatMessageItem>? held)
            ? held!.Find(m => m.MessageId == messageId)?.RoomSeq ?? 0
            : 0;
        if (!_timelines.TryRemove(roomId, messageId, out List<ChatMessageItem>? list))
        {
            return false;
        }

        this.RoomList.ShowLastMessage(roomId, removedSeq, list!.FindLast(static m => !m.IsSystem), loc);
        return true;
    }

    public (bool IsNewMessage, string RoomTitle, bool IsNotificationSuppressed) AppendOrReplaceMessage(
        Guid roomId,
        ChatMessageItem message,
        Guid activeRoomId,
        bool isAtBottom,
        LocalizationService loc)
    {
        ConversationRoomItem? room = this.FindRoom(roomId);
        message = this.Name?.Invoke(message) ?? message;
        (_, bool isUnknown, bool isStale) = _timelines.Put(roomId, message, room?.Section == WorkspaceSection.InternalChat);
        return this.RoomList.ApplyMessage(roomId, message, isUnknown, isStale, message.RepliesToMe, activeRoomId, isAtBottom, loc);
    }
}
