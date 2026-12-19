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

    /// <summary>
    /// Resolves the active caller, the room, and the caller's membership (which may be <see langword="null"/>).
    /// A missing membership is not mapped to a status so callers such as organization Admin/Owner can still be authorized.
    /// </summary>
    public static async Task<RoomAccessCheck> RequireRoomActorAsync(
        IMemberDirectoryReader memberDirectory,
        IRoomStore roomStore,
        RequestContext context,
        RoomId roomId,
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
        return new RoomAccessCheck(OpStatus.Ok, caller, room, membership);
    }

    public static async Task<RoomAccessCheck> RequireRoomMemberAsync(
        IMemberDirectoryReader memberDirectory,
        IRoomStore roomStore,
        RequestContext context,
        RoomId roomId,
        bool requireActiveRoom = false,
        CancellationToken ct = default)
    {
        RoomAccessCheck actor = await RequireRoomActorAsync(memberDirectory, roomStore, context, roomId, ct)
            .ConfigureAwait(false);
        if (!actor.IsOk)
        {
            return actor;
        }

        RoomRecord room = actor.Room!;
        if (actor.Membership is null)
        {
            return new RoomAccessCheck(ChatDomainPolicy.ResolveNonMemberStatus(room.Kind), actor.Caller, room, null);
        }

        if (requireActiveRoom && room.ArchivedAt is not null)
        {
            return new RoomAccessCheck(OpStatus.Forbidden, actor.Caller, room, actor.Membership);
        }

        return actor;
    }
}
