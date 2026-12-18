// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.Shell.Services;

/// <summary>
/// Live <see cref="IWorkspaceSession"/> wrapping a key-pinned <see cref="ISocketSession"/> over Nalix WebSocket.
/// </summary>
public sealed partial class SocketWorkspaceSession : IWorkspaceSession
{
    private readonly ISocketSession _socket;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly WorkspaceObjectTransferService _objectTransfer;
    private readonly IDisposable _timelineSub;
    private readonly IDisposable _listSub;
    private readonly IDisposable _labelsSub;
    private readonly IDisposable _contactsSub;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SocketWorkspaceSession"/>.</summary>
    public SocketWorkspaceSession(
        ServerAccountDescriptor account,
        ISocketSession socket,
        LocalizationService? localization = null,
        TimeProvider? time = null,
        SidecarStorageHttpClient? storageClient = null)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(socket);

        this.Account = account;
        _socket = socket;
        _loc = localization ?? new LocalizationService();
        _time = time ?? TimeProvider.System;
        _objectTransfer = new WorkspaceObjectTransferService(
            socket,
            storageClient ?? new SidecarStorageHttpClient(account.ScopeKey));

        _timelineSub = _socket.SubscribeRoomTimeline(this.OnTimelinePush);
        _listSub = _socket.SubscribeRoomListChanges(this.OnListPush);
        _labelsSub = _socket.SubscribeConversationLabelsChanged(this.OnLabelsPush);
        _contactsSub = _socket.SubscribeContactsChanged(this.OnContactsPush);
    }

    /// <inheritdoc />
    public ServerAccountDescriptor Account { get; private set; }

    /// <inheritdoc />
    public event Action<ChatMessageItem>? MessageReceived;

    /// <inheritdoc />
    public event Action<Guid, long, int>? RoomReadStateUpdated;

    /// <inheritdoc />
    public event Action<IReadOnlyList<ConversationLabelItem>>? LabelsChanged;

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationRoomItem>> LoadRoomsAsync(CancellationToken ct = default)
    {
        SyncRoomsOutcome outcome = await _socket.SyncRoomsAsync(ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return [];
        }

        DateTimeOffset nowUtc = _time.GetUtcNow();
        List<ConversationRoomItem> rooms = new(outcome.Rooms.Count);
        for (int i = 0; i < outcome.Rooms.Count; i++)
        {
            rooms.Add(WorkspaceModelMapper.MapRoomSummary(outcome.Rooms[i], _loc, nowUtc));
        }

        return rooms;
    }

    /// <inheritdoc />
    public Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default)
        => _socket.ChangeOwnPasswordAsync(currentPassword, newPassword, revokeOtherSessions, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChatMessageItem>> LoadMessagesAsync(Guid roomId, CancellationToken ct = default)
    {
        SyncRoomOutcome outcome = await _socket.SyncRoomAsync(roomId, sinceModSeq: 0, limit: 200, ct: ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return [];
        }

        List<ChatMessageItem> items = new(outcome.Messages.Count);
        for (int i = 0; i < outcome.Messages.Count; i++)
        {
            items.Add(WorkspaceModelMapper.MapMessage(
                outcome.Messages[i],
                this.Account.MemberId,
                this.Account.DisplayName,
                _loc));
        }

        return items;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<RoomMemberSnapshot> members) = await _socket
            .ListRoomMembersAsync(roomId, ct)
            .ConfigureAwait(false);

        if (status != OpStatus.Ok || members.Count == 0)
        {
            return [];
        }

        List<ConversationMemberItem> result = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            result.Add(WorkspaceModelMapper.MapRoomMember(members[i], _loc));
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<ChatMessageItem> SendMessageAsync(
        Guid roomId,
        Guid clientMessageId,
        string body,
        QuoteReplyPreview? quoteReply,
        bool isInternalNote,
        IReadOnlyList<Guid> mentionIds,
        CancellationToken ct = default)
    {
        if (isInternalNote)
        {
            throw new NotSupportedException("Omnichannel internal notes are not supported over the internal chat socket session.");
        }
        ArgumentNullException.ThrowIfNull(mentionIds);
        Guid[] mentions = mentionIds.Count == 0 ? [] : [.. mentionIds];

        SendMessageOutcome outcome = await _socket.SendMessageAsync(
            roomId,
            clientMessageId,
            body,
            quoteReply?.TargetMessageId,
            mentions,
            mentionAll: false,
            ct: ct).ConfigureAwait(false);

        return new ChatMessageItem
        {
            MessageId = outcome.IsOk ? outcome.MessageId : clientMessageId,
            RoomId = roomId,
            RoomSeq = outcome.RoomSeq,
            ClientMessageId = clientMessageId,
            SenderId = this.Account.MemberId,
            SenderName = this.Account.DisplayName,
            SenderColorIndex = 0,
            IsMine = true,
            Body = body,
            QuoteReply = quoteReply,
            DeliveryState = outcome.IsOk ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            CreatedAtUtc = outcome.CreatedAtUnixMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(outcome.CreatedAtUnixMs)
                : _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReactionSummaryItem>> ToggleReactionAsync(
        Guid roomId,
        Guid messageId,
        string emoji,
        CancellationToken ct = default)
    {
        _ = roomId;
        _ = messageId;
        _ = emoji;
        _ = ct;
        return Task.FromResult<IReadOnlyList<ReactionSummaryItem>>([]);
    }

    /// <inheritdoc />
    public async Task MarkReadAsync(Guid roomId, long upToRoomSeq, CancellationToken ct = default)
        => _ = await _socket.MarkRoomReadAsync(roomId, upToRoomSeq, ct).ConfigureAwait(false);

    /// <inheritdoc />
    public Task SendTypingAsync(Guid roomId, bool isTyping, CancellationToken ct = default)
    {
        _ = roomId;
        _ = isTyping;
        _ = ct;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<ConversationRoomItem> CreateChannelAsync(
        string name,
        string topic,
        bool isPrivate = true,
        IReadOnlyList<Guid>? initialMemberIds = null,
        CancellationToken ct = default)
    {
        RoomKind kind = isPrivate ? RoomKind.PrivateChannel : RoomKind.PublicChannel;
        Guid[]? initialIds = initialMemberIds is { Count: > 0 } ? [.. initialMemberIds] : null;
        OpenRoomOutcome outcome = await _socket.CreateChannelAsync(kind, name, topic, initialMemberIds: initialIds, ct: ct).ConfigureAwait(false);

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = isPrivate ? ConversationKind.PrivateChannel : ConversationKind.PublicChannel,
            Title = name,
            Topic = topic,
            AvatarColorIndex = AvatarPalette.FromId(outcome.RoomId),
            MemberCount = 1 + (initialIds?.Length ?? 0),
            MyRole = RoomMemberRole.Owner,
            LastSeq = outcome.LastSeq,
            LastActivityAtUtc = _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadOrganizationDirectoryAsync(CancellationToken ct = default)
    {
        (OpStatus status, IReadOnlyList<OrganizationMemberSnapshot> members) = await _socket
            .ListOrganizationMembersAsync(ct)
            .ConfigureAwait(false);
        if (status != OpStatus.Ok || members.Count == 0)
        {
            return [];
        }

        List<ConversationMemberItem> result = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            OrganizationMemberSnapshot member = members[i];
            if (member.MemberId == this.Account.MemberId)
            {
                continue;
            }

            result.Add(WorkspaceModelMapper.MapDirectoryMember(member));
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<ConversationRoomItem?> OpenDirectConversationAsync(Guid peerMemberId, CancellationToken ct = default)
    {
        OpenRoomOutcome outcome = await _socket.OpenDirectRoomAsync(peerMemberId, ct).ConfigureAwait(false);
        if (!outcome.IsOk || outcome.RoomId == Guid.Empty)
        {
            return null;
        }

        return new ConversationRoomItem
        {
            RoomId = outcome.RoomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.Direct,
            ExternalChannel = ExternalChannelKind.None,
            PeerMemberId = peerMemberId,
            Title = _loc.Format("FallbackMemberNameFormat", peerMemberId.ToString("N")[..6]),
            AvatarColorIndex = AvatarPalette.FromId(outcome.RoomId),
            LastSeq = outcome.LastSeq,
            MemberCount = 2,
            LastActivityAtUtc = _time.GetUtcNow(),
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationLabelItem>> LoadLabelsAsync(CancellationToken ct = default)
    {
        SyncConversationLabelsOutcome outcome = await _socket.SyncConversationLabelsAsync(ct).ConfigureAwait(false);
        return outcome.IsOk ? WorkspaceModelMapper.MapLabels(outcome.Labels) : [];
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, ConversationLabelItem? Label)> UpsertLabelAsync(
        Guid labelId,
        string name,
        byte colorIndex,
        int sortOrder,
        IReadOnlyList<Guid> roomIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roomIds);
        Guid[] rawRoomIds = roomIds.Count == 0 ? [] : [.. roomIds];
        UpsertConversationLabelOutcome outcome = await _socket
            .UpsertConversationLabelAsync(labelId, name, colorIndex, sortOrder, rawRoomIds, ct)
            .ConfigureAwait(false);

        return (outcome.Status, outcome.Label is null ? null : WorkspaceModelMapper.MapLabel(outcome.Label));
    }

    /// <inheritdoc />
    public Task<OpStatus> DeleteLabelAsync(Guid labelId, CancellationToken ct = default)
        => _socket.DeleteConversationLabelAsync(labelId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetRoomLabelsAsync(
        Guid roomId,
        IReadOnlyList<Guid> labelIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labelIds);
        Guid[] rawLabelIds = labelIds.Count == 0 ? [] : [.. labelIds];
        return _socket.SetRoomConversationLabelsAsync(roomId, rawLabelIds, ct);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timelineSub.Dispose();
        _listSub.Dispose();
        _labelsSub.Dispose();
        _contactsSub.Dispose();
        _objectTransfer.Dispose();
        await _socket.DisposeAsync().ConfigureAwait(false);
    }

    private void OnLabelsPush(IReadOnlyList<ConversationLabelSnapshot> labels)
        => this.LabelsChanged?.Invoke(WorkspaceModelMapper.MapLabels(labels));

    private void OnTimelinePush(ChatTimelinePush push)
        => this.MessageReceived?.Invoke(WorkspaceModelMapper.MapMessage(
            push.Message,
            this.Account.MemberId,
            this.Account.DisplayName,
            _loc));

    private void OnListPush(ChatRoomListPush push)
    {
        if (push.ChangeKind == RoomListChangeKind.ReadStateUpdated)
        {
            this.RoomReadStateUpdated?.Invoke(push.RoomId, push.LastReadSeq, push.MentionCount);
        }
    }
}
