// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>
/// Result of validating an active caller, target room, and caller membership.
/// </summary>
internal readonly record struct RoomAccessCheck(
    OpStatus Status,
    MemberRecord? Caller,
    RoomRecord? Room,
    RoomMemberRecord? Membership)
{
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>
/// Shared guard consolidating active-caller, room existence, membership, and archival checks across services.
/// </summary>
internal static class CallerRoomAccessGuard
{
    public static async Task<(OpStatus Status, MemberRecord? Caller)> RequireActiveCallerAsync(
        IMemberDirectoryReader memberDirectory,
        RequestContext context,
        CancellationToken ct)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return (OpStatus.Unauthorized, null);
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(memberDirectory, context, ct)
            .ConfigureAwait(false);
        return caller is null ? (OpStatus.Forbidden, null) : (OpStatus.Ok, caller);
    }

    public static async Task<RoomAccessCheck> RequireRoomMemberAsync(
        IMemberDirectoryReader memberDirectory,
        IRoomStore roomStore,
        RequestContext context,
        RoomId roomId,
        bool requireActiveRoom = false,
        CancellationToken ct = default)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new RoomAccessCheck(OpStatus.Unauthorized, null, null, null);
        }

        if (roomId.IsEmpty)
        {
            return new RoomAccessCheck(OpStatus.Invalid, null, null, null);
        }

        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return new RoomAccessCheck(OpStatus.Forbidden, null, null, null);
        }

        RoomRecord? room = await roomStore
            .GetRoomAsync(context.OrganizationId, roomId, ct)
            .ConfigureAwait(false);
        if (room is null)
        {
            return new RoomAccessCheck(OpStatus.NotFound, caller, null, null);
        }

        RoomMemberRecord? membership = await roomStore
            .GetRoomMemberAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (membership is null)
        {
            return new RoomAccessCheck(ChatDomainPolicy.ResolveNonMemberStatus(room.Kind), caller, room, null);
        }

        if (requireActiveRoom && room.ArchivedAt is not null)
        {
            return new RoomAccessCheck(OpStatus.Forbidden, caller, room, membership);
        }

        return new RoomAccessCheck(OpStatus.Ok, caller, room, membership);
    }
}
