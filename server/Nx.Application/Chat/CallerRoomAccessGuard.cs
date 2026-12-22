// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Chat;

/// <summary>The active caller of a room operation: only what the room services use.</summary>
internal sealed record RoomCaller(MemberId Id, string DisplayName);

/// <summary>
/// Result of validating an active caller, target room, and caller membership.
/// </summary>
internal readonly record struct RoomAccessCheck(
    OpStatus Status,
    RoomCaller? Caller,
    RoomRecord? Room,
    RoomMemberRecord? Membership,
    bool ChatReceiptsEnabled = false)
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
        IRoomAccessStore roomAccessStore,
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default)
    {
        // The store reads the caller itself; the argument stays because callers outside the chat services pass it too.
        System.ArgumentNullException.ThrowIfNull(memberDirectory);

        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return new RoomAccessCheck(OpStatus.Unauthorized, null, null, null);
        }

        if (roomId.IsEmpty)
        {
            return new RoomAccessCheck(OpStatus.Invalid, null, null, null);
        }

        RoomActorRead read = await roomAccessStore
            .GetRoomActorAsync(context.OrganizationId, roomId, context.MemberId, ct)
            .ConfigureAwait(false);
        if (read.CallerStatus != MemberStatus.Active)
        {
            return new RoomAccessCheck(OpStatus.Forbidden, null, null, null);
        }

        RoomCaller caller = new(context.MemberId, read.CallerDisplayName);
        return read.Room is null
            ? new RoomAccessCheck(OpStatus.NotFound, caller, null, null)
            : new RoomAccessCheck(OpStatus.Ok, caller, read.Room.Room, read.Room.Membership, read.ChatReceiptsEnabled);
    }

    public static async Task<RoomAccessCheck> RequireRoomMemberAsync(
        IMemberDirectoryReader memberDirectory,
        IRoomAccessStore roomAccessStore,
        RequestContext context,
        RoomId roomId,
        bool requireActiveRoom = false,
        CancellationToken ct = default)
    {
        RoomAccessCheck actor = await RequireRoomActorAsync(memberDirectory, roomAccessStore, context, roomId, ct)
            .ConfigureAwait(false);
        if (!actor.IsOk)
        {
            return actor;
        }

        RoomRecord room = actor.Room!;
        if (actor.Membership is null)
        {
            return actor with { Status = ChatDomainPolicy.ResolveNonMemberStatus(room.Kind) };
        }

        if (requireActiveRoom && room.ArchivedAt is not null)
        {
            return actor with { Status = OpStatus.Forbidden };
        }

        return actor;
    }
}
