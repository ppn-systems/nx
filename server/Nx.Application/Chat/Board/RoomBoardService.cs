// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat.Board;

/// <summary>
/// Implements group board (notes, announcements, polls, reminders) operations.
/// </summary>
public sealed class RoomBoardService : IRoomBoardService
{
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IRoomBoardStore _boardStore;
    private readonly IRoomSendPrecheckStore _sendPrecheckStore;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomBoardService"/>.</summary>
    public RoomBoardService(
        IRoomAccessStore roomAccessStore,
        IRoomBoardStore boardStore,
        IRoomSendPrecheckStore sendPrecheckStore,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(roomAccessStore);
        ArgumentNullException.ThrowIfNull(boardStore);
        ArgumentNullException.ThrowIfNull(sendPrecheckStore);
        ArgumentNullException.ThrowIfNull(time);

        _roomAccessStore = roomAccessStore;
        _boardStore = boardStore;
        _sendPrecheckStore = sendPrecheckStore;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<RoomBoardItemRecord> Items)> ListRoomBoardItemsAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return (access.Status, []);
        }

        IReadOnlyList<RoomBoardItemRecord> items = await _boardStore
            .ListRoomBoardItemsAsync(context.OrganizationId, roomId, ct)
            .ConfigureAwait(false);

        return (OpStatus.Ok, items);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, RoomBoardItemRecord? Item)> UpsertRoomBoardItemAsync(
        RequestContext context,
        BoardItemId? itemId,
        RoomId roomId,
        RoomBoardItemKind kind,
        string title,
        string content,
        DateTimeOffset? dueAtUtc,
        bool isPinned,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty
            || kind is not (RoomBoardItemKind.Note or RoomBoardItemKind.Reminder)
            || !ChatDomainPolicy.TryNormalizeBoardItem(title, content, out string normalizedTitle, out string normalizedContent))
        {
            return (OpStatus.Invalid, null);
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return (access.Status, null);
        }

        if (!RoomAuthorizer.CanManageBoardItems(context.Role, access.Room!, access.Membership))
        {
            return (OpStatus.Forbidden, null);
        }

        RoomBoardItemRecord? existing = null;
        if (itemId is { IsEmpty: false } existingId)
        {
            existing = await _boardStore.GetRoomBoardItemAsync(context.OrganizationId, roomId, existingId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                return (OpStatus.NotFound, null);
            }
        }

        DateTimeOffset now = _time.GetUtcNow();
        bool isReminder = kind == RoomBoardItemKind.Reminder;
        bool keepDueAt = false;
        DateTimeOffset? dueAt = null;
        if (isReminder)
        {
            // The wire carries milliseconds: an untouched time is the same one to the millisecond, and may have passed.
            keepDueAt = dueAtUtc is { } asked
                && existing is { Kind: RoomBoardItemKind.Reminder, DueAt: { } stored }
                && stored.ToUnixTimeMilliseconds() == asked.ToUnixTimeMilliseconds();
            if (!keepDueAt && (dueAtUtc is null || dueAtUtc <= now))
            {
                return (OpStatus.Invalid, null);
            }

            dueAt = dueAtUtc;
        }

        if (isReminder || existing?.Kind == RoomBoardItemKind.Reminder)
        {
            OpStatus alert = await this.MayAlertRoomAsync(context, access, ct).ConfigureAwait(false);
            if (alert != OpStatus.Ok)
            {
                return (alert, null);
            }
        }

        RoomBoardItemRecord record = new()
        {
            OrganizationId = context.OrganizationId,
            Id = existing?.Id ?? BoardItemId.NewVersion7(),
            RoomId = roomId,
            AuthorId = context.MemberId,
            AuthorName = access.Caller!.DisplayName,
            Kind = kind,
            Title = normalizedTitle,
            Content = normalizedContent,
            DueAt = dueAt,
            IsPinned = isPinned,
            CreatedAt = now,
            UpdatedAt = now,
        };

        if (existing is not null)
        {
            RoomBoardItemRecord? updated = await _boardStore
                .UpdateRoomBoardItemAsync(context.OrganizationId, record, keepDueAt, ct)
                .ConfigureAwait(false);
            return updated is null ? (OpStatus.NotFound, null) : (OpStatus.Ok, updated);
        }

        (RoomBoardItemRecord? saved, bool boardFull) = await _boardStore
            .CreateRoomBoardItemAsync(context.OrganizationId, record, ct)
            .ConfigureAwait(false);
        if (boardFull)
        {
            return (OpStatus.Conflict, null);
        }

        return saved is null ? (OpStatus.NotFound, null) : (OpStatus.Ok, saved);
    }

    // A reminder alerts the room, so making or changing one needs what posting there needs.
    private async Task<OpStatus> MayAlertRoomAsync(RequestContext context, RoomAccessCheck access, CancellationToken ct)
    {
        RoomRecord room = access.Room!;
        if (!RoomAuthorizer.CanManageReminders(context.Role, access.Membership, room.MemberCount, ChatDomainPolicy.LargeChannelMemberThreshold)
            || !RoomAuthorizer.CanPostMessage(context.Permissions, room, access.Membership))
        {
            return OpStatus.Forbidden;
        }

        if (room.Kind != RoomKind.Direct)
        {
            return OpStatus.Ok;
        }

        RoomSendPrecheck precheck = await _sendPrecheckStore
            .GetSendPrecheckAsync(context.OrganizationId, room.Id, context.MemberId, [], ct)
            .ConfigureAwait(false);
        return precheck.DirectMessageAllowed == false ? OpStatus.Forbidden : OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteRoomBoardItemAsync(
        RequestContext context,
        RoomId roomId,
        BoardItemId itemId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || itemId.IsEmpty)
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

        if (!RoomAuthorizer.CanManageBoardItems(context.Role, access.Room!, access.Membership))
        {
            return OpStatus.Forbidden;
        }

        RoomBoardItemRecord? existing = await _boardStore
            .GetRoomBoardItemAsync(context.OrganizationId, roomId, itemId, ct)
            .ConfigureAwait(false);
        if (existing is null)
        {
            return OpStatus.NotFound;
        }

        if (existing.Kind == RoomBoardItemKind.Reminder
            && !RoomAuthorizer.CanManageReminders(context.Role, access.Membership, access.Room!.MemberCount, ChatDomainPolicy.LargeChannelMemberThreshold))
        {
            return OpStatus.Forbidden;
        }

        bool deleted = await _boardStore.DeleteRoomBoardItemAsync(context.OrganizationId, roomId, itemId, ct).ConfigureAwait(false);
        return deleted ? OpStatus.Ok : OpStatus.NotFound;
    }
}
