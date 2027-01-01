// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Internal;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Chat.Messages;

/// <summary>
/// Handles message edit and recall: validates membership and permissions, delegates the sequenced write to
/// <see cref="IMessageMutationStore"/>, and publishes the committed snapshot strictly after the commit.
/// </summary>
public sealed class RoomMessageActionService : IRoomMessageActionService
{
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IMessageMutationStore _mutationStore;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoomMessageActionService"/>.</summary>
    public RoomMessageActionService(
        IRoomAccessStore roomAccessStore,
        IMessageMutationStore mutationStore,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(roomAccessStore);
        ArgumentNullException.ThrowIfNull(mutationStore);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _roomAccessStore = roomAccessStore;
        _mutationStore = mutationStore;
        _chatNotifier = chatNotifier;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OpStatus> EditMessageAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        string body,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty || !ChatDomainPolicy.IsValidMessageBody(body))
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        // An edit puts new text in front of the room, so it follows the posting rules of a send. The store checks the room again under its lock.
        if (!context.Permissions.HasPermission(Permissions.ChatMessageEditOwn)
            || !RoomAuthorizer.CanPostMessage(context.Permissions, access.Room!, access.Membership))
        {
            return OpStatus.Forbidden;
        }

        MessageMutationResult result = await _mutationStore
            .EditMessageAsync(context.OrganizationId, roomId, messageId, context.MemberId, body, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (result is { Status: MessageMutationStatus.Updated, Message: { } edited })
        {
            await _chatNotifier.PublishRoomMessageChangedAsync(
                context.OrganizationId,
                edited,
                result.HiddenFrom,
                RoomTimelineEventKind.MessageEdited,
                excludeConnectionKey: null,
                ct: ct).ConfigureAwait(false);

            _logger.MessageEdited(context.OrganizationId.Value, edited.RoomId.Value, edited.Id.Value, edited.ModSeq);
        }

        return Map(result.Status);
    }

    /// <inheritdoc />
    public async Task<OpStatus> RecallMessageAsync(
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
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        bool canRecallOwn = context.Permissions.HasPermission(Permissions.ChatMessageDeleteOwn);
        bool canRemoveOthers = RoomAuthorizer.CanRemoveOthersMessages(context.Permissions, context.Role, access.Room!, access.Membership);
        if (!MessageMutationPolicy.CanAttemptRecall(canRecallOwn, canRemoveOthers))
        {
            return OpStatus.Forbidden;
        }

        MessageMutationResult result = await _mutationStore
            .RecallMessageAsync(
                context.OrganizationId,
                roomId,
                messageId,
                context.MemberId,
                canRecallOwn,
                canRemoveOthers,
                ChatDomainPolicy.AuthorRecallWindow,
                _time.GetUtcNow(),
                ct)
            .ConfigureAwait(false);

        if (result is { Status: MessageMutationStatus.Updated, Message: { } recalled })
        {
            await _chatNotifier.PublishRoomMessageChangedAsync(
                context.OrganizationId,
                recalled,
                result.HiddenFrom,
                RoomTimelineEventKind.MessageRecalled,
                excludeConnectionKey: null,
                ct: ct).ConfigureAwait(false);

            _logger.MessageRecalled(context.OrganizationId.Value, recalled.RoomId.Value, recalled.Id.Value, recalled.ModSeq);
        }

        return Map(result.Status);
    }

    private static OpStatus Map(MessageMutationStatus status) => status switch
    {
        MessageMutationStatus.Updated or MessageMutationStatus.NoOp => OpStatus.Ok,
        MessageMutationStatus.NotFound => OpStatus.NotFound,
        MessageMutationStatus.NotAuthor or MessageMutationStatus.WindowExpired or MessageMutationStatus.PostForbidden => OpStatus.Forbidden,
        MessageMutationStatus.NotEditable => OpStatus.Conflict,
        _ => OpStatus.Fault,
    };
}
