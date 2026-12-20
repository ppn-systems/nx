// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Implements per-member conversation preferences, history clearing, message pinning, room search, and mutual groups.
/// </summary>
public sealed class RoomPreferenceService : IRoomPreferenceService
{
    private readonly IRoomStore _roomStore;
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IRoomPreferenceStore _preferenceStore;
    private readonly IMessagePinStore _pinStore;
    private readonly IMessageSearchStore _searchStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomPreferenceService"/>.</summary>
    public RoomPreferenceService(
        IRoomStore roomStore,
        IRoomAccessStore roomAccessStore,
        IRoomPreferenceStore preferenceStore,
        IMessagePinStore pinStore,
        IMessageSearchStore searchStore,
        IMemberDirectoryReader memberDirectory,
        IChatRealtimeNotifier chatNotifier,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(preferenceStore);
        ArgumentNullException.ThrowIfNull(pinStore);
        ArgumentNullException.ThrowIfNull(searchStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(time);

        _roomStore = roomStore;
        _roomAccessStore = roomAccessStore;
        _preferenceStore = preferenceStore;
        _pinStore = pinStore;
        _searchStore = searchStore;
        _memberDirectory = memberDirectory;
        _chatNotifier = chatNotifier;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoomPreferenceAsync(
        RequestContext context,
        RoomId roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        if (!ChatDomainPolicy.TryFromWireMutedUntilUnixMs(mutedUntilUnixMs, out DateTimeOffset? mutedUntil))
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();

        bool updated = await _preferenceStore
            .SetRoomPreferenceAsync(
                context.OrganizationId,
                roomId,
                context.MemberId,
                isPinned,
                isPinned ? now : null,
                mutedUntil,
                isHidden,
                ct)
            .ConfigureAwait(false);

        if (!updated)
        {
            return OpStatus.NotFound;
        }

        await _chatNotifier.PublishRoomListChangedAsync(
            context.OrganizationId,
            context.MemberId,
            roomId,
            RoomListChangeKind.MetadataUpdated,
            ct: ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetRoomNotifyLevelAsync(
        RequestContext context,
        RoomId roomId,
        NotifyLevel level,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || level is not (NotifyLevel.Default or NotifyLevel.All or NotifyLevel.Mentions or NotifyLevel.None))
        {
            return OpStatus.Invalid;
        }

        bool updated = await _preferenceStore
            .SetRoomNotifyLevelAsync(context.OrganizationId, roomId, context.MemberId, level, ct)
            .ConfigureAwait(false);

        if (!updated)
        {
            return OpStatus.NotFound;
        }

        await _chatNotifier.PublishRoomListChangedAsync(
            context.OrganizationId,
            context.MemberId,
            roomId,
            RoomListChangeKind.MetadataUpdated,
            ct: ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> HideMessageForMeAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        bool hidden = await _preferenceStore
            .HideMessageForMemberAsync(context.OrganizationId, roomId, context.MemberId, messageId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        return hidden ? OpStatus.Ok : OpStatus.NotFound;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ClearRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long upToRoomSeq,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || upToRoomSeq < 0)
        {
            return OpStatus.Invalid;
        }

        bool cleared = await _preferenceStore
            .ClearRoomHistoryAsync(context.OrganizationId, roomId, context.MemberId, upToRoomSeq, ct)
            .ConfigureAwait(false);

        return cleared ? OpStatus.Ok : OpStatus.NotFound;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetMessagePinnedAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        bool isPinned,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        (OpStatus callerStatus, _) = await CallerRoomAccessGuard
            .RequireActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (callerStatus != OpStatus.Ok)
        {
            return callerStatus;
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return OpStatus.NotFound;
        }

        RoomMemberRecord? membership = await _roomStore.GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct).ConfigureAwait(false);
        if (!RoomAuthorizer.CanPinMessages(context.Permissions, context.Role, room, membership))
        {
            return OpStatus.Forbidden;
        }

        MessageRecord? updated = await _pinStore
            .SetMessagePinnedAsync(context.OrganizationId, roomId, messageId, context.MemberId, isPinned, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (updated is null)
        {
            return OpStatus.NotFound;
        }

        await _chatNotifier.PublishRoomMessageCreatedAsync(
            context.OrganizationId,
            updated,
            excludeConnectionKey: null,
            ct: ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<MessageRecord> Messages)> SearchRoomMessagesAsync(
        RequestContext context,
        RoomId roomId,
        string query,
        MemberId? senderMemberId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int limit,
        SearchCursor? before = null,
        CancellationToken ct = default)
    {
        string normalizedQuery = (query ?? string.Empty).Normalize(NormalizationForm.FormC);
        if (normalizedQuery.Trim().Length > ChatDomainPolicy.MaxSearchQueryLength)
        {
            return (OpStatus.Invalid, []);
        }

        int clampedLimit = Math.Clamp(
            limit <= 0 ? ChatDomainPolicy.DefaultSearchLimit : limit,
            1,
            ChatDomainPolicy.MaxSearchLimit);
        MemberId? senderFilter = senderMemberId is { IsEmpty: false } s ? s : null;

        IReadOnlyList<MessageRecord> matches;
        if (roomId.IsEmpty)
        {
            // All-chats scope: membership comes from the SQL join on room_member for the caller; no room guard applies.
            matches = await _searchStore
                .SearchMessagesAllRoomsAsync(
                    context.OrganizationId,
                    context.MemberId,
                    normalizedQuery,
                    senderFilter,
                    fromUtc,
                    toUtc,
                    clampedLimit,
                    before,
                    ct)
                .ConfigureAwait(false);
        }
        else
        {
            RoomAccessCheck access = await CallerRoomAccessGuard
                .RequireRoomMemberAsync(_memberDirectory, _roomAccessStore, context, roomId, ct: ct)
                .ConfigureAwait(false);
            if (!access.IsOk)
            {
                return (access.Status, []);
            }

            matches = await _searchStore
                .SearchRoomMessagesAsync(
                    context.OrganizationId,
                    roomId,
                    context.MemberId,
                    normalizedQuery,
                    senderFilter,
                    fromUtc,
                    toUtc,
                    clampedLimit,
                    before,
                    ct)
                .ConfigureAwait(false);
        }

        return (OpStatus.Ok, ChatDomainPolicy.SanitizeRecalledMessages(matches));
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<RoomSummaryRecord> Rooms)> ListMutualGroupsAsync(
        RequestContext context,
        MemberId peerMemberId,
        CancellationToken ct = default)
    {
        if (peerMemberId.IsEmpty || peerMemberId == context.MemberId)
        {
            return (OpStatus.Invalid, []);
        }

        MemberRecord? peer = await _memberDirectory.GetMemberAsync(context.OrganizationId, peerMemberId, ct).ConfigureAwait(false);
        if (peer is null)
        {
            return (OpStatus.NotFound, []);
        }

        IReadOnlyList<RoomSummaryRecord> mutual = await _preferenceStore
            .ListMutualGroupsAsync(context.OrganizationId, context.MemberId, peerMemberId, ct)
            .ConfigureAwait(false);

        return (OpStatus.Ok, mutual);
    }
}
