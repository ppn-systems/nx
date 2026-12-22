// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Application.Internal;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Handles per-member message reactions: validates the emoji, membership and permission, delegates the sequenced write to
/// <see cref="IMessageReactionStore"/>, and publishes the committed viewer-neutral snapshot strictly after the commit.
/// </summary>
public sealed class RoomReactionService : IRoomReactionService
{
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IMessageReactionStore _reactionStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoomReactionService"/>.</summary>
    public RoomReactionService(
        IRoomAccessStore roomAccessStore,
        IMessageReactionStore reactionStore,
        IMemberDirectoryReader memberDirectory,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(roomAccessStore);
        ArgumentNullException.ThrowIfNull(reactionStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _roomAccessStore = roomAccessStore;
        _reactionStore = reactionStore;
        _memberDirectory = memberDirectory;
        _chatNotifier = chatNotifier;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetReactionAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        string emoji,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty || !ReactionEmoji.TryNormalize(emoji, out string canonical))
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_memberDirectory, _roomAccessStore, context, roomId, requireActiveRoom: true, ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        if (!context.Permissions.HasPermission(Permissions.ChatMessagePost))
        {
            return OpStatus.Forbidden;
        }

        MessageReactionResult result = await _reactionStore
            .SetReactionAsync(context.OrganizationId, roomId, messageId, context.MemberId, canonical, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (result is { Status: MessageReactionStatus.Updated, Message: { } changed })
        {
            await this.PublishAsync(context, changed, ct).ConfigureAwait(false);
            _logger.ReactionSet(context.OrganizationId.Value, changed.RoomId.Value, changed.Id.Value, changed.ModSeq);
        }

        return Map(result.Status);
    }

    /// <inheritdoc />
    public async Task<OpStatus> RemoveReactionAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_memberDirectory, _roomAccessStore, context, roomId, requireActiveRoom: true, ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        MessageReactionResult result = await _reactionStore
            .RemoveReactionAsync(context.OrganizationId, roomId, messageId, context.MemberId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (result is { Status: MessageReactionStatus.Updated, Message: { } changed })
        {
            await this.PublishAsync(context, changed, ct).ConfigureAwait(false);
            _logger.ReactionRemoved(context.OrganizationId.Value, changed.RoomId.Value, changed.Id.Value, changed.ModSeq);
        }

        return Map(result.Status);
    }

    private static OpStatus Map(MessageReactionStatus status) => status switch
    {
        MessageReactionStatus.Updated or MessageReactionStatus.NoOp => OpStatus.Ok,
        MessageReactionStatus.NotFound => OpStatus.NotFound,
        MessageReactionStatus.NotReactable => OpStatus.Conflict,
        _ => OpStatus.Fault,
    };

    private Task PublishAsync(RequestContext context, MessageRecord changed, CancellationToken ct)
        => _chatNotifier.PublishRoomMessageChangedAsync(
            context.OrganizationId,
            changed,
            RoomTimelineEventKind.MessageReactionsChanged,
            excludeConnectionKey: null,
            ct: ct);
}
