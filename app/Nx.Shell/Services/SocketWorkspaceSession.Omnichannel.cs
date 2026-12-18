// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    private const int OmniConversationSyncLimit = 200;
    private const int OmniMaxPages = 5;

    private readonly Lock _namesLock = new();
    private IReadOnlyDictionary<Guid, string>? _memberNames;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? OmnichannelLabelsChanged;

    /// <inheritdoc />
    public event Action<ConversationRoomItem>? OmnichannelConversationChanged;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged;

    /// <inheritdoc />
    public Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default)
        => Task.FromResult(this.BuildChannelAccountNotices());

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
        ConversationState state,
        CancellationToken ct = default)
    {
        OpStatus status = await _socket.SetOmniConversationStateAsync(roomId, state, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.UpdateOmniRoomAsync(roomId, r => r with { OmniState = state }, ct).ConfigureAwait(false);
        }

        return status;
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
                await this.RefreshChannelAccountsAsync(ct).ConfigureAwait(false);
                Dictionary<Guid, string> knownPhones = [];
                foreach (KeyValuePair<Guid, ConversationRoomItem> previous in _omniRooms)
                {
                    knownPhones[previous.Key] = previous.Value.CustomerHandle;
                }

                _omniRooms.Clear();
                for (int i = 0; i < outcome.Conversations.Count; i++)
                {
                    ConversationRoomItem room = OmnichannelModelMapper.MapConversation(outcome.Conversations[i], names, _loc, this.IsSendUnavailable(outcome.Conversations[i].ChannelAccountId));
                    if (knownPhones.TryGetValue(room.RoomId, out string? phone))
                    {
                        room = room with { CustomerHandle = phone };
                    }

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

        if (!isInternalNote && outcome.Status == OpStatus.Unavailable)
        {
            // The server refused because the account cannot send; remember it so the composer shows the same state.
            await this.UpdateOmniRoomAsync(roomId, r => r with { IsExternalSendUnavailable = true }, ct).ConfigureAwait(false);
            if (_omniRooms.TryGetValue(roomId, out ConversationRoomItem? unavailableRoom))
            {
                this.OmnichannelConversationChanged?.Invoke(unavailableRoom);
            }
        }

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
        ConversationRoomItem mapped = OmnichannelModelMapper.MapConversation(push, names, _loc, this.IsSendUnavailable(push.ChannelAccountId));
        ConversationRoomItem room;
        if (_omniRooms.TryGetValue(push.ConversationId, out ConversationRoomItem? existing))
        {
            room = mapped with
            {
                LastReadSeq = existing.LastReadSeq,
                UnreadCount = (int)Math.Max(0, push.LastSeq - existing.LastReadSeq),
                IsPinned = existing.IsPinned,
                IsMuted = existing.IsMuted,
                CustomerHandle = existing.CustomerHandle,
                OmniTagIds = push.TagIds.Count > 0 ? mapped.OmniTagIds : existing.OmniTagIds,
            };
        }
        else
        {
            room = mapped with { LastReadSeq = 0, UnreadCount = (int)push.LastSeq };
        }

        bool tagsChanged = !_omniRooms.TryGetValue(room.RoomId, out ConversationRoomItem? before)
            ? room.OmniTagIds.Count > 0
            : !before.OmniTagIds.SequenceEqual(room.OmniTagIds);
        _omniRooms[room.RoomId] = room;
        _ = this.PersistOmniRoomAsync(room);
        this.OmnichannelConversationChanged?.Invoke(room);
        if (tagsChanged)
        {
            this.OmnichannelLabelsChanged?.Invoke(this.BuildLabels());
        }
    }

    // A conversation cannot send when its account is known and not Active; an unknown account counts as available
    // (the server stays the guard). Only the state is kept here, never the reason.
    private bool IsSendUnavailable(Guid channelAccountId)
        => channelAccountId != Guid.Empty
        && _channelAccounts.TryGetValue(channelAccountId, out (ChannelKind Kind, string DisplayName, ChannelAccountState State) account)
        && account.State != ChannelAccountState.Active;

    private async Task RefreshChannelAccountsAsync(CancellationToken ct)
    {
        try
        {
            ListChannelAccountsOutcome outcome = await _socket.ListChannelAccountsAsync(ct).ConfigureAwait(false);
            if (!outcome.IsOk)
            {
                return;
            }

            _channelAccounts.Clear();
            for (int i = 0; i < outcome.Accounts.Count; i++)
            {
                ChannelAccountSnapshot account = outcome.Accounts[i];
                _channelAccounts[account.ChannelAccountId] = (account.Kind, account.DisplayName, account.State);
            }

            _callerCanManageChannelAccounts = outcome.CallerCanManage;
            this.ChannelAccountNoticesChanged?.Invoke(this.BuildChannelAccountNotices());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed account list never fails the room sync; the previous states stay.
        }
    }

    private void OnChannelAccountPush(ChannelAccountSnapshot push)
    {
        _channelAccounts[push.ChannelAccountId] = (push.Kind, push.DisplayName, push.State);
        bool unavailable = push.State != ChannelAccountState.Active;
        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _omniRooms)
        {
            ConversationRoomItem room = pair.Value;
            if (room.OmniChannelAccountId != push.ChannelAccountId || room.IsExternalSendUnavailable == unavailable)
            {
                continue;
            }

            ConversationRoomItem updated = room with { IsExternalSendUnavailable = unavailable };
            _omniRooms[pair.Key] = updated;
            _ = this.PersistOmniRoomAsync(updated);
            this.OmnichannelConversationChanged?.Invoke(updated);
        }

        this.ChannelAccountNoticesChanged?.Invoke(this.BuildChannelAccountNotices());
    }

    private IReadOnlyList<ChannelAccountNoticeItem> BuildChannelAccountNotices()
    {
        if (!_callerCanManageChannelAccounts)
        {
            return [];
        }

        return
        [
            .. _channelAccounts
                .Where(static a => a.Value.Kind == ChannelKind.ZaloPersonal && a.Value.State == ChannelAccountState.NeedsRelogin)
                .Select(static a => new ChannelAccountNoticeItem(a.Key, a.Value.DisplayName))
                .OrderBy(static n => n.DisplayName, StringComparer.OrdinalIgnoreCase),
        ];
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
