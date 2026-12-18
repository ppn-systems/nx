// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.LocalStore;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    private const int OmniConversationSyncLimit = 200;
    private const int OmniMaxPages = 5;

    private readonly List<QuickReplyTemplate> _quickReplies = [];
    private readonly List<ConversationLabelItem> _omnichannelLabels = [];
    private readonly Lock _namesLock = new();
    private IReadOnlyDictionary<Guid, string>? _memberNames;
    private readonly Dictionary<Guid, (string Name, string Handle)> _omnichannelCustomerInfo = [];

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged;

    /// <inheritdoc />
    public event Action<ConversationRoomItem>? OmnichannelConversationChanged;

    /// <inheritdoc />
    public Task<IReadOnlyList<QuickReplyTemplate>> LoadQuickRepliesAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<QuickReplyTemplate>>([.. _quickReplies]);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);

        IReadOnlyDictionary<Guid, string> names = await this.GetMemberNamesAsync(assigneeMemberIds, ct).ConfigureAwait(false);
        List<Guid> requestedIds = [];
        List<Guid> resolvedIds = [];
        List<string> resolvedNames = [];
        HashSet<Guid> seen = [];

        for (int i = 0; i < assigneeMemberIds.Count; i++)
        {
            Guid memberId = assigneeMemberIds[i];
            if (memberId == Guid.Empty || !seen.Add(memberId))
            {
                continue;
            }

            requestedIds.Add(memberId);
            if (names.TryGetValue(memberId, out string? name))
            {
                resolvedIds.Add(memberId);
                resolvedNames.Add(name);
            }
        }

        OpStatus status = await _socket
            .SetOmniConversationAssigneesAsync(roomId, requestedIds, ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok)
        {
            return (status, [], string.Empty);
        }

        string summary = string.Join(", ", resolvedNames);
        await this.UpdateOmniRoomAsync(
            roomId,
            r => r with { AssigneeMemberIds = resolvedIds, AssigneeName = summary },
            ct).ConfigureAwait(false);
        return (OpStatus.Ok, resolvedIds, summary);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetOmnichannelStateAsync(
        Guid roomId,
        OmniConversationState state,
        CancellationToken ct = default)
    {
        OpStatus status = await _socket.SetOmniConversationStateAsync(roomId, state, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.UpdateOmniRoomAsync(roomId, r => r with { OmniState = state }, ct).ConfigureAwait(false);
        }

        return status;
    }

    /// <inheritdoc />
    public Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerHandle,
        CancellationToken ct = default)
    {
        _ = ct;
        string trimmedName = (customerName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return Task.FromResult(OpStatus.Invalid);
        }

        _omnichannelCustomerInfo[roomId] = (trimmedName, (customerHandle ?? string.Empty).Trim());
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> UpsertQuickReplyAsync(
        string shortcut,
        string title,
        string content,
        CancellationToken ct = default)
    {
        _ = ct;
        string normalizedShortcut = NormalizeQuickReplyShortcut(shortcut);
        string trimmedTitle = (title ?? string.Empty).Trim();
        string trimmedContent = (content ?? string.Empty).Trim();

        if (normalizedShortcut.Length <= 1 || string.IsNullOrEmpty(trimmedTitle) || string.IsNullOrEmpty(trimmedContent))
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Invalid, [.. _quickReplies]));
        }

        QuickReplyTemplate updated = new(normalizedShortcut, trimmedTitle, trimmedContent);
        int existingIndex = _quickReplies.FindIndex(q => string.Equals(q.Shortcut, normalizedShortcut, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            _quickReplies[existingIndex] = updated;
        }
        else
        {
            _quickReplies.Add(updated);
        }

        return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Ok, [.. _quickReplies]));
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<QuickReplyTemplate> Templates)> DeleteQuickReplyAsync(
        string shortcut,
        CancellationToken ct = default)
    {
        _ = ct;
        string normalizedShortcut = NormalizeQuickReplyShortcut(shortcut);
        if (normalizedShortcut.Length <= 1)
        {
            return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Invalid, [.. _quickReplies]));
        }

        _ = _quickReplies.RemoveAll(q => string.Equals(q.Shortcut, normalizedShortcut, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult<(OpStatus, IReadOnlyList<QuickReplyTemplate>)>((OpStatus.Ok, [.. _quickReplies]));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadOmnichannelLabelsAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult<IReadOnlyList<ConversationLabelItem>>([.. _omnichannelLabels]);
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertOmnichannelLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
    {
        _ = ct;
        string trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 40)
        {
            return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Invalid, null));
        }

        Guid targetId = labelId == Guid.Empty ? Guid.CreateVersion7() : labelId;
        for (int i = 0; i < _omnichannelLabels.Count; i++)
        {
            if (_omnichannelLabels[i].LabelId != targetId
                && string.Equals(_omnichannelLabels[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Conflict, null));
            }
        }

        ConversationLabelItem item = new()
        {
            LabelId = targetId,
            Name = trimmed,
            ColorIndex = Math.Min(colorIndex, (byte)7),
            SortOrder = Math.Max(0, sortOrder),
            RoomIds = [.. roomIds],
        };

        int existingIndex = _omnichannelLabels.FindIndex(l => l.LabelId == targetId);
        if (existingIndex >= 0)
        {
            _omnichannelLabels[existingIndex] = item;
        }
        else
        {
            _omnichannelLabels.Add(item);
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult<(OpStatus, ConversationLabelItem?)>((OpStatus.Ok, item));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteOmnichannelLabelAsync(Guid labelId, CancellationToken ct = default)
    {
        _ = ct;
        int removed = _omnichannelLabels.RemoveAll(l => l.LabelId == labelId);
        if (removed == 0)
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult(OpStatus.Ok);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetOmnichannelRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        _ = ct;

        HashSet<Guid> targetSet = [.. labelIds];
        for (int i = 0; i < _omnichannelLabels.Count; i++)
        {
            ConversationLabelItem current = _omnichannelLabels[i];
            bool shouldHave = targetSet.Contains(current.LabelId);
            List<Guid> updated = [.. current.RoomIds];
            if (shouldHave && !updated.Contains(roomId))
            {
                updated.Add(roomId);
                _omnichannelLabels[i] = current with { RoomIds = updated };
            }
            else if (!shouldHave && updated.Remove(roomId))
            {
                _omnichannelLabels[i] = current with { RoomIds = updated };
            }
        }

        this.OmnichannelLabelsChanged?.Invoke([.. _omnichannelLabels]);
        return Task.FromResult(OpStatus.Ok);
    }

    private static string NormalizeQuickReplyShortcut(string? shortcut)
    {
        string trimmed = (shortcut ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        return trimmed.ToLowerInvariant();
    }

    private async Task AppendOmnichannelRoomsAsync(List<ConversationRoomItem> rooms, CancellationToken ct)
    {
        try
        {
            SyncOmniConversationsOutcome outcome = await _socket
                .SyncOmniConversationsAsync(OmniConversationSyncLimit, ct)
                .ConfigureAwait(false);

            if (outcome.Status == OpStatus.Forbidden)
            {
                _omniRooms.Clear();
                return;
            }

            if (outcome.IsOk)
            {
                List<Guid> assigneeIds = [];
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    assigneeIds.AddRange(outcome.Conversations[i].AssigneeMemberIds);
                }

                IReadOnlyDictionary<Guid, string> names = await this.GetMemberNamesAsync(assigneeIds, ct).ConfigureAwait(false);
                _omniRooms.Clear();
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    ConversationRoomItem room = OmnichannelModelMapper.MapConversation(outcome.Conversations[i], names, _loc);
                    _omniRooms[room.RoomId] = room;
                    rooms.Add(room);
                }

                return;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall through to the cached omnichannel rooms.
        }

        await this.AppendCachedOmnichannelRoomsAsync(rooms, ct).ConfigureAwait(false);
    }

    private async Task AppendCachedOmnichannelRoomsAsync(List<ConversationRoomItem> rooms, CancellationToken ct)
    {
        IReadOnlyList<ConversationRoomItem> cached = await this.LoadCachedRoomsAsync(ct).ConfigureAwait(false);
        for (int i = 0; i < cached.Count; i++)
        {
            if (cached[i].Section == WorkspaceSection.Omnichannel)
            {
                _omniRooms[cached[i].RoomId] = cached[i];
                rooms.Add(cached[i]);
            }
        }
    }

    private async Task<IReadOnlyList<ChatMessageItem>> LoadOmnichannelMessagesAsync(Guid roomId, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<ChatMessageItem> cached = await _store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
            long afterSeq = 0;
            for (int i = 0; i < cached.Count; i++)
            {
                if (cached[i].RoomSeq > afterSeq)
                {
                    afterSeq = cached[i].RoomSeq;
                }
            }

            ConversationRoomItem room = _omniRooms[roomId];
            if (cached.Count == 0)
            {
                afterSeq = Math.Max(0, room.LastSeq - CachedMessageLimit);
            }

            for (int page = 0; page < OmniMaxPages; page++)
            {
                SyncOmniConversationOutcome outcome = await _socket
                    .SyncOmniConversationAsync(roomId, afterSeq, CachedMessageLimit, ct)
                    .ConfigureAwait(false);
                if (!outcome.IsOk)
                {
                    break;
                }

                if (outcome.Messages.Count > 0)
                {
                    List<Guid> senderIds = [];
                    for (int i = 0; i < outcome.Messages.Count; i++)
                    {
                        senderIds.Add(outcome.Messages[i].SenderMemberId);
                    }

                    IReadOnlyDictionary<Guid, string> names = await this.GetMemberNamesAsync(senderIds, ct).ConfigureAwait(false);
                    List<StoredMessage> stored = new(outcome.Messages.Count);
                    for (int i = 0; i < outcome.Messages.Count; i++)
                    {
                        ChatMessageItem item = OmnichannelModelMapper.MapMessage(
                            outcome.Messages[i], room, this.Account.MemberId, this.Account.DisplayName, names);
                        stored.Add(new StoredMessage(item, 0, 0));
                        if (item.RoomSeq > afterSeq)
                        {
                            afterSeq = item.RoomSeq;
                        }
                    }

                    await _store.UpsertMessagesAsync(roomId, stored, ct).ConfigureAwait(false);
                }

                if (!outcome.Limited || outcome.Messages.Count == 0)
                {
                    break;
                }
            }

            return await _store.LoadMessagesAsync(roomId, CachedMessageLimit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await this.LoadCachedMessagesAsync(roomId, ct).ConfigureAwait(false);
        }
    }

    private async Task<ChatMessageItem> SendOmnichannelMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        CancellationToken ct)
    {
        SendOmniMessageOutcome outcome = isInternalNote
            ? await _socket.AddOmniInternalNoteAsync(roomId, clientMessageId, body, ct).ConfigureAwait(false)
            : await _socket.SendOmniReplyAsync(roomId, clientMessageId, body, ct).ConfigureAwait(false);

        ChatMessageItem sent = new()
        {
            MessageId = outcome.IsOk ? outcome.MessageId : clientMessageId,
            RoomId = roomId,
            RoomSeq = outcome.Seq,
            ClientMessageId = clientMessageId,
            SenderId = this.Account.MemberId,
            SenderName = this.Account.DisplayName,
            SenderColorIndex = 0,
            IsMine = true,
            IsInternalNote = isInternalNote,
            Body = body,
            QuoteReply = quoteReply,
            DeliveryState = outcome.IsOk ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = outcome.CreatedAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(outcome.CreatedAtUnixMs)
                : _time.GetUtcNow(),
        };

        if (outcome.IsOk)
        {
            try
            {
                await _store.UpsertMessagesAsync(roomId, [new StoredMessage(sent, 0, 0)], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The cache is best-effort; a failed write never fails the send.
            }
        }

        return sent;
    }

    private async Task MarkOmnichannelReadAsync(Guid roomId, long upToSeq, CancellationToken ct)
    {
        OpStatus status = await _socket.MarkOmniConversationReadAsync(roomId, upToSeq, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.UpdateOmniRoomAsync(roomId, r => r with { LastReadSeq = upToSeq, UnreadCount = 0 }, ct).ConfigureAwait(false);
        }
    }

    private async Task UpdateOmniRoomAsync(Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> update, CancellationToken ct)
    {
        if (!_omniRooms.TryGetValue(roomId, out ConversationRoomItem? room))
        {
            return;
        }

        ConversationRoomItem updated = update(room);
        _omniRooms[roomId] = updated;
        try
        {
            await _store.UpsertRoomAsync(updated, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write.
        }
    }

    /// <summary>Returns member id to display name, refreshing the cached directory when an id is unknown.</summary>
    private async Task<IReadOnlyDictionary<Guid, string>> GetMemberNamesAsync(IReadOnlyList<Guid> neededIds, CancellationToken ct)
    {
        IReadOnlyDictionary<Guid, string>? current;
        lock (_namesLock)
        {
            current = _memberNames;
        }

        if (current is not null)
        {
            bool allKnown = true;
            for (int i = 0; i < neededIds.Count; i++)
            {
                if (neededIds[i] != Guid.Empty && !current.ContainsKey(neededIds[i]))
                {
                    allKnown = false;
                    break;
                }
            }

            if (allKnown)
            {
                return current;
            }
        }

        try
        {
            IReadOnlyList<ConversationMemberItem> directory = await this.LoadOrganizationDirectoryAsync(ct).ConfigureAwait(false);
            Dictionary<Guid, string> map = new(directory.Count + 1)
            {
                [this.Account.MemberId] = this.Account.DisplayName,
            };
            for (int i = 0; i < directory.Count; i++)
            {
                map[directory[i].MemberId] = directory[i].DisplayName;
            }

            lock (_namesLock)
            {
                _memberNames = map;
            }

            return map;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return current ?? new Dictionary<Guid, string> { [this.Account.MemberId] = this.Account.DisplayName };
        }
    }

    private void OnOmniMessagePush(OmniMessageSnapshot push)
    {
        if (!_omniRooms.TryGetValue(push.ConversationId, out ConversationRoomItem? room))
        {
            // The conversation event that follows adds the room.
            return;
        }

        IReadOnlyDictionary<Guid, string> names;
        lock (_namesLock)
        {
            names = _memberNames ?? new Dictionary<Guid, string>();
        }

        ChatMessageItem item = OmnichannelModelMapper.MapMessage(push, room, this.Account.MemberId, this.Account.DisplayName, names);
        _ = this.PersistPushAsync(new StoredMessage(item, 0, 0));
        this.MessageReceived?.Invoke(item);
    }

    private void OnOmniConversationPush(OmniConversationSnapshot push)
    {
        IReadOnlyDictionary<Guid, string> names;
        lock (_namesLock)
        {
            names = _memberNames ?? new Dictionary<Guid, string>();
        }

        // The server zeroes LastReadSeq/UnreadCount on group pushes: read state stays local.
        ConversationRoomItem mapped = OmnichannelModelMapper.MapConversation(push, names, _loc);
        ConversationRoomItem room;
        if (_omniRooms.TryGetValue(push.ConversationId, out ConversationRoomItem? existing))
        {
            room = mapped with
            {
                LastReadSeq = existing.LastReadSeq,
                UnreadCount = (int)Math.Max(0, push.LastSeq - existing.LastReadSeq),
                IsPinned = existing.IsPinned,
                IsMuted = existing.IsMuted,
            };
        }
        else
        {
            room = mapped with { LastReadSeq = 0, UnreadCount = (int)push.LastSeq };
        }

        _omniRooms[room.RoomId] = room;
        _ = this.PersistOmniRoomAsync(room);
        this.OmnichannelConversationChanged?.Invoke(room);
    }

    private async Task PersistOmniRoomAsync(ConversationRoomItem room)
    {
        try
        {
            await _store.UpsertRoomAsync(room, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write.
        }
    }
}
