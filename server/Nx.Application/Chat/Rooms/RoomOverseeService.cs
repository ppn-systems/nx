// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Rooms;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;

namespace Nx.Application.Chat.Rooms;

/// <summary>
/// Read-only, audited oversee access to channels the caller is not a member of.
/// The constructor deliberately accepts no realtime, publisher or room-write collaborator, so the
/// "invisible and inert" rule is enforced by the type signature.
/// </summary>
public sealed class RoomOverseeService : IRoomOverseeService
{
    private const int DefaultRoomsLimit = 50;
    private const int MaxRoomsLimit = 200;

    private readonly IRoomOverseeStore _store;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="RoomOverseeService"/>.</summary>
    public RoomOverseeService(IRoomOverseeStore store, IMemberDirectoryReader memberDirectory, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _memberDirectory = memberDirectory;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<OverseeRoomsResult> ListOverseeRoomsAsync(
        RequestContext context,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.CheckCallerAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new OverseeRoomsResult { Status = gate };
        }

        int normalizedLimit = ChatDomainPolicy.ClampPageLimit(limit, DefaultRoomsLimit, MaxRoomsLimit);
        (bool hasMore, IReadOnlyList<OverseeRoomRecord> rooms) = await _store
            .ListOverseeRoomsAsync(context.OrganizationId, context.MemberId, afterRoomId, normalizedLimit, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        return new OverseeRoomsResult { Status = OpStatus.Ok, HasMore = hasMore, Rooms = rooms };
    }

    /// <inheritdoc />
    public async Task<OverseeHistoryResult> ReadOverseeRoomHistoryAsync(
        RequestContext context,
        RoomId roomId,
        long beforeRoomSeq,
        int limit,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.CheckCallerAsync(context, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new OverseeHistoryResult { Status = gate };
        }

        if (roomId.IsEmpty)
        {
            return new OverseeHistoryResult { Status = OpStatus.Invalid };
        }

        int normalizedLimit = ChatDomainPolicy.ClampPageLimit(
            limit,
            ChatDomainPolicy.DefaultHistoryLimit,
            ChatDomainPolicy.MaxHistoryLimit);
        long normalizedBefore = beforeRoomSeq <= 0 ? long.MaxValue : beforeRoomSeq;

        OverseeReadOutcome outcome = await _store
            .ReadOverseeHistoryAsync(context.OrganizationId, context.MemberId, roomId, normalizedBefore, normalizedLimit, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (outcome.Status != OpStatus.Ok)
        {
            return new OverseeHistoryResult { Status = outcome.Status };
        }

        return new OverseeHistoryResult
        {
            Status = OpStatus.Ok,
            HasMore = outcome.HasMore,
            Messages = ChatDomainPolicy.SanitizeRecalledMessages(outcome.Messages),
        };
    }

    private async Task<OpStatus> CheckCallerAsync(RequestContext context, CancellationToken ct)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        if (!RoomAuthorizer.CanOversee(context.Permissions))
        {
            return OpStatus.Forbidden;
        }

        MemberRecord? caller = await CallerAccess
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        return caller is null ? OpStatus.Forbidden : OpStatus.Ok;
    }
}
