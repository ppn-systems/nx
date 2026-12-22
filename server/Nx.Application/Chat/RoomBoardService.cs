// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat;

/// <summary>
/// Implements group board (notes, announcements, polls, reminders) operations.
/// </summary>
public sealed class RoomBoardService : IRoomBoardService
{
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IRoomBoardStore _boardStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomBoardService"/>.</summary>
    public RoomBoardService(
        IRoomAccessStore roomAccessStore,
        IRoomBoardStore boardStore,
        IMemberDirectoryReader memberDirectory,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(roomAccessStore);
        ArgumentNullException.ThrowIfNull(boardStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(time);

        _roomAccessStore = roomAccessStore;
        _boardStore = boardStore;
        _memberDirectory = memberDirectory;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<RoomBoardItemRecord> Items)> ListRoomBoardItemsAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_memberDirectory, _roomAccessStore, context, roomId, ct: ct)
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
            .RequireRoomMemberAsync(_memberDirectory, _roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (access.Status is OpStatus.Invalid or OpStatus.Unauthorized or OpStatus.NotFound || access.Caller is null || access.Room is null)
        {
            return (access.Status == OpStatus.Ok ? OpStatus.Forbidden : access.Status, null);
        }

        if (!RoomAuthorizer.CanManageBoardItems(context.Role, access.Room, access.Membership))
        {
            return (OpStatus.Forbidden, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        RoomBoardItemRecord record = new()
        {
            OrganizationId = context.OrganizationId,
            Id = itemId is { IsEmpty: false } existingId ? existingId : BoardItemId.NewVersion7(),
            RoomId = roomId,
            AuthorId = context.MemberId,
            AuthorName = access.Caller.DisplayName,
            Kind = kind,
            Title = normalizedTitle,
            Content = normalizedContent,
            DueAt = dueAtUtc,
            IsPinned = isPinned,
            CreatedAt = now,
            UpdatedAt = now,
        };

        RoomBoardItemRecord? saved = await _boardStore.UpsertRoomBoardItemAsync(context.OrganizationId, record, ct).ConfigureAwait(false);
        return saved is null ? (OpStatus.NotFound, null) : (OpStatus.Ok, saved);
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
            .RequireRoomMemberAsync(_memberDirectory, _roomAccessStore, context, roomId, ct: ct)
            .ConfigureAwait(false);
        if (access.Status is OpStatus.Invalid or OpStatus.Unauthorized or OpStatus.NotFound || access.Room is null)
        {
            return access.Status == OpStatus.Ok ? OpStatus.Forbidden : access.Status;
        }

        if (!RoomAuthorizer.CanManageBoardItems(context.Role, access.Room, access.Membership))
        {
            return OpStatus.Forbidden;
        }

        bool deleted = await _boardStore.DeleteRoomBoardItemAsync(context.OrganizationId, roomId, itemId, ct).ConfigureAwait(false);
        return deleted ? OpStatus.Ok : OpStatus.NotFound;
    }
}
