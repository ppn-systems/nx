// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Ephemeral typing fan-out and read-position queries. Holds no state: typing is never persisted and receivers expire entries themselves.
/// Without an organization store or notifier the service fails closed: no signal is published and no read state is exposed.
/// </summary>
public sealed class RoomPresenceService : IRoomPresenceService
{
    private readonly IRoomStore _roomStore;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IOrganizationStore? _organizations;
    private readonly IRoomPresenceNotifier? _notifier;

    /// <summary>Initializes a new <see cref="RoomPresenceService"/>.</summary>
    public RoomPresenceService(
        IRoomStore roomStore,
        IMemberDirectoryReader memberDirectory,
        IOrganizationStore? organizations,
        IRoomPresenceNotifier? notifier)
    {
        ArgumentNullException.ThrowIfNull(roomStore);
        ArgumentNullException.ThrowIfNull(memberDirectory);

        _roomStore = roomStore;
        _memberDirectory = memberDirectory;
        _organizations = organizations;
        _notifier = notifier;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetTypingAsync(
        RequestContext context,
        RoomId roomId,
        bool isTyping,
        ulong? sourceConnectionKey,
        CancellationToken ct = default)
    {
        (OpStatus status, RoomRecord? room) = await this.AuthorizeAsync(context, roomId, ct).ConfigureAwait(false);
        if (status != OpStatus.Ok || room is null)
        {
            return status;
        }

        if (room.ArchivedAt is not null || !ChatReceiptPolicy.CanFanOutTyping(room.MemberCount))
        {
            return OpStatus.Ok;
        }

        if (_notifier is null || !await this.ReceiptsEnabledAsync(context.OrganizationId, ct).ConfigureAwait(false))
        {
            return OpStatus.Ok;
        }

        await _notifier
            .PublishTypingAsync(context.OrganizationId, roomId, context.MemberId, isTyping, sourceConnectionKey, ct)
            .ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, RoomReadStates States)> GetRoomReadStatesAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        (OpStatus status, RoomRecord? room) = await this.AuthorizeAsync(context, roomId, ct).ConfigureAwait(false);
        if (status != OpStatus.Ok || room is null)
        {
            return (status, default);
        }

        if (!await this.ReceiptsEnabledAsync(context.OrganizationId, ct).ConfigureAwait(false))
        {
            return (OpStatus.Ok, new RoomReadStates(false, false, [], []));
        }

        IReadOnlyList<RoomMemberRecord> members = await _roomStore
            .ListRoomMembersAsync(context.OrganizationId, roomId, ct)
            .ConfigureAwait(false);

        bool aggregate = !ChatReceiptPolicy.IsSmallRoom(room.MemberCount);
        List<MemberId> ids = aggregate ? [] : new(members.Count);
        List<long> seqs = new(members.Count);
        foreach (RoomMemberRecord member in members)
        {
            if (member.MemberId == context.MemberId)
            {
                continue;
            }

            if (!aggregate)
            {
                ids.Add(member.MemberId);
            }

            seqs.Add(member.LastReadSeq);
        }

        return (OpStatus.Ok, new RoomReadStates(true, aggregate, ids, seqs));
    }

    private async Task<(OpStatus Status, RoomRecord? Room)> AuthorizeAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct)
    {
        if (roomId.IsEmpty)
        {
            return (OpStatus.Invalid, null);
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return (OpStatus.Forbidden, null);
        }

        RoomRecord? room = await _roomStore.GetRoomAsync(context.OrganizationId, roomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            return (OpStatus.NotFound, null);
        }

        RoomMemberRecord? membership = await _roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);
        return membership is null
            ? (ChatDomainPolicy.ResolveNonMemberStatus(room.Kind), null)
            : (OpStatus.Ok, room);
    }

    private async Task<bool> ReceiptsEnabledAsync(OrganizationId organizationId, CancellationToken ct)
    {
        if (_organizations is null)
        {
            return false;
        }

        OrganizationRecord? organization = await _organizations.GetOrganizationAsync(organizationId, ct).ConfigureAwait(false);
        return organization is not null && organization.ChatReceiptsEnabled;
    }
}
