// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public event Action<Guid>? OmnichannelConversationGone
    {
        add => _omnichannelRooms.ConversationGone += value;
        remove => _omnichannelRooms.ConversationGone -= value;
    }

    /// <inheritdoc />
    public event Action<Guid>? OmnichannelMessagesCaughtUp
    {
        add => _omnichannelRooms.MessagesCaughtUp += value;
        remove => _omnichannelRooms.MessagesCaughtUp -= value;
    }

    /// <inheritdoc />
    public Task<OpStatus> SetOmnichannelManualUnreadAsync(Guid roomId, bool unread, CancellationToken ct = default)
        => _markers.SetManualUnreadAsync(roomId, unread, ct);

    /// <inheritdoc />
    public event Action<ConversationRoomItem>? OmnichannelConversationChanged
    {
        add => _channelRoomStore.RoomChanged += value;
        remove => _channelRoomStore.RoomChanged -= value;
    }

    /// <inheritdoc />
    public event Action<IReadOnlyList<ChannelAccountNoticeItem>>? ChannelAccountNoticesChanged
    {
        add => _channelAccounts.ChannelAccountNoticesChanged += value;
        remove => _channelAccounts.ChannelAccountNoticesChanged -= value;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ChannelAccountNoticeItem>> LoadChannelAccountNoticesAsync(CancellationToken ct = default)
        => _channelAccounts.LoadChannelAccountNoticesAsync();

    /// <inheritdoc />
    public string? FindChannelAccountName(Guid channelAccountId) => _channelAccounts.FindName(channelAccountId);

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<Guid> AssigneeIds, string AssigneeSummary)> SetOmnichannelAssigneesAsync(
        Guid roomId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
        => _omnichannelRooms.SetAssigneesAsync(roomId, assigneeMemberIds, ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, ConversationRoomItem? Room)> MakeOmnichannelConversationKnownAsync(Guid roomId, CancellationToken ct = default)
        => this.IsCustomerAccessWithheld
            ? Task.FromResult<(OpStatus, ConversationRoomItem?)>((OpStatus.NotFound, null))
            : _omnichannelRooms.MakeKnownAsync(roomId, ct);

    private void OnChannelMessagePush(ChannelMessageSnapshot push)
    {
        _channelRecall.OnChannelMessage(push.MessageId, push.IsRecalled);

        // The conversation can be held before anybody was told: what waited goes first, with this state of it.
        if (_channelRoomStore.Contains(push.ConversationId) && _channelRoomStore.HasWaiting(push.ConversationId))
        {
            bool waited = _channelRoomStore.TryMergeWaiting(push);
            this.AnnounceWaiting(push.ConversationId);
            if (waited)
            {
                return;
            }
        }

        this.TakeChannelMessage(push, isSilent: false);
    }

    private void TakeChannelMessage(ChannelMessageSnapshot push, bool isSilent)
    {
        if (_channelPush.TryMapMessage(push, out ChatMessageItem? item))
        {
            _ = this.PersistPushAsync(new StoredMessage(item, item.ChangeSeq));
            if (!isSilent)
            {
                this.MessageReceived?.Invoke(item);
            }
        }
    }

    // Tells the listeners of a held conversation that messages wait for, which releases them.
    private void AnnounceWaiting(Guid conversationId)
    {
        if (_channelRoomStore.HasWaiting(conversationId) && _channelRoomStore.TryGet(conversationId, out ConversationRoomItem? room))
        {
            _channelRoomStore.RaiseRoomChanged(room);
        }
    }

    private void ReleaseWaiting(Guid conversationId)
    {
        if (_disposed)
        {
            return;
        }

        foreach (WaitingChannelMessages.Released waiting in _channelRoomStore.TakeWaiting(conversationId))
        {
            this.TakeChannelMessage(waiting.Message, waiting.IsSilent);
        }
    }

    private void OnConversationPush(ConversationSnapshot push)
    {
        if (this.IsCustomerAccessWithheld)
        {
            return;
        }

        OmnichannelPushMapper.ConversationPushResult result = _channelPush.MapConversation(push);
        _ = _channelRoomStore.PersistAsync(result.Room);
        _channelRoomStore.RaiseRoomChanged(result.Room);
        if (result.TagsChanged)
        {
            _tags.RaiseLabelsChanged();
        }
    }

    private void OnConversationRemovedPush(Guid conversationId) => _ = _omnichannelRooms.DropRemovedAsync(conversationId);

    /// <inheritdoc />
    public bool IsChannelAccountManager(Guid channelAccountId) => _channelAccounts.IsChannelAccountManager(channelAccountId);

    private Task<IReadOnlyList<ChatMessageItem>> LoadRoutedMessagesAsync(Guid roomId, CancellationToken ct)
        => _oversee.Contains(roomId) ? this.NamedAsync(_oversee.LoadMessagesAsync(roomId, ct), ct) : _omnichannelRooms.LoadMessagesAsync(roomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default) => new ChannelContactMergeService(_socket.ChannelContacts, this, _channelRoomStore).MergeAsync(roomId, sourceContactIds, ct);
}
