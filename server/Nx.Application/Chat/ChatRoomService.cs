// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat;

/// <summary>
/// Composite facade implementing <see cref="IChatRoomService"/> by delegating to
/// <see cref="RoomLifecycleService"/>, <see cref="RoomMessagingService"/>, and <see cref="RoomSyncService"/>.
/// </summary>
public sealed class ChatRoomService : IChatRoomService
{
    /// <summary>Maximum UTF-8 byte length of a message body (8 KB).</summary>
    public const int MaxMessageBodyUtf8Bytes = ChatDomainPolicy.MaxMessageBodyUtf8Bytes;

    /// <summary>Maximum character length of a channel name.</summary>
    public const int MaxRoomNameLength = ChatDomainPolicy.MaxRoomNameLength;

    /// <summary>Maximum character length of a channel topic.</summary>
    public const int MaxRoomTopicLength = ChatDomainPolicy.MaxRoomTopicLength;

    /// <summary>Maximum number of structured direct mentions per message.</summary>
    public const int MaxMentionsPerMessage = ChatDomainPolicy.MaxMentionsPerMessage;

    /// <summary>Member count threshold above which <c>@all</c> requires moderator/owner privileges.</summary>
    public const int LargeChannelMemberThreshold = ChatDomainPolicy.LargeChannelMemberThreshold;

    /// <summary>Default <c>SyncRoom</c> page size.</summary>
    public const int DefaultSyncLimit = ChatDomainPolicy.DefaultSyncLimit;

    /// <summary>Maximum <c>SyncRoom</c> page size.</summary>
    public const int MaxSyncLimit = ChatDomainPolicy.MaxSyncLimit;

    /// <summary>Default <c>GetRoomHistory</c> page size.</summary>
    public const int DefaultHistoryLimit = ChatDomainPolicy.DefaultHistoryLimit;

    /// <summary>Maximum <c>GetRoomHistory</c> page size.</summary>
    public const int MaxHistoryLimit = ChatDomainPolicy.MaxHistoryLimit;

    private readonly RoomLifecycleService _lifecycle;
    private readonly RoomMessagingService _messaging;
    private readonly RoomSyncService _sync;

    /// <summary>Initializes a new <see cref="ChatRoomService"/>.</summary>
    public ChatRoomService(
        IChatStore chatStore,
        IMemberDirectoryReader memberDirectory,
        IRealtimePublisher realtime,
        TimeProvider time,
        ILogger<ChatRoomService> logger)
    {
        ArgumentNullException.ThrowIfNull(chatStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _lifecycle = new RoomLifecycleService(
            chatStore,
            memberDirectory,
            realtime,
            realtime,
            time,
            logger);
        _messaging = new RoomMessagingService(
            chatStore,
            chatStore,
            memberDirectory,
            realtime,
            time,
            logger);
        _sync = new RoomSyncService(chatStore, chatStore, memberDirectory, realtime);
    }

    /// <inheritdoc />
    public Task BindConnectionRoomsAsync(RequestContext context, CancellationToken ct = default)
        => _lifecycle.BindConnectionRoomsAsync(context, ct);

    /// <inheritdoc />
    public Task<OpenRoomResult> OpenDirectRoomAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
        => _lifecycle.OpenDirectRoomAsync(context, peerMemberId, ct);

    /// <inheritdoc />
    public Task<OpenRoomResult> CreateChannelAsync(
        RequestContext context,
        CreateChannelCommand command,
        CancellationToken ct = default)
        => _lifecycle.CreateChannelAsync(context, command, ct);

    /// <inheritdoc />
    public Task<OpStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _lifecycle.JoinPublicChannelAsync(context, roomId, ct);

    /// <inheritdoc />
    public Task<OpStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
        => _lifecycle.AddRoomMembersAsync(context, roomId, memberIds, ct);

    /// <inheritdoc />
    public Task<OpStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
        => _lifecycle.LeaveRoomAsync(context, roomId, ct);

    /// <inheritdoc />
    public Task<SendMessageResult> SendMessageAsync(
        RequestContext context,
        SendMessageCommand command,
        CancellationToken ct = default)
        => _messaging.SendMessageAsync(context, command, ct);

    /// <inheritdoc />
    public Task<OpStatus> MarkRoomReadAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
        => _messaging.MarkRoomReadAsync(context, roomId, upToRoomSeq, ct);

    /// <inheritdoc />
    public Task<SyncRoomsResult> SyncRoomsAsync(RequestContext context, CancellationToken ct = default)
        => _sync.SyncRoomsAsync(context, ct);

    /// <inheritdoc />
    public Task<SyncRoomResult> SyncRoomAsync(
        RequestContext context,
        RoomId roomId,
        long sinceModSeq,
        int limit,
        CancellationToken ct = default)
        => _sync.SyncRoomAsync(context, roomId, sinceModSeq, limit, ct);

    /// <inheritdoc />
    public Task<GetRoomHistoryResult> GetRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
        => _sync.GetRoomHistoryAsync(context, roomId, beforeRoomSeq, limit, ct);
}
