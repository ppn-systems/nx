// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Internal;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Identity;

/// <summary>
/// Organization-unit administration. Every operation first requires an authenticated organization context and the explicit
/// <see cref="Permissions.OrganizationUnitManage"/> node (never implied by member administration), then runs one store
/// transaction; realtime fan-out happens only after that transaction commits and never fails the request.
/// </summary>
public sealed class OrganizationUnitService : IOrganizationUnitService
{
    private readonly IOrganizationUnitStore _store;
    private readonly IChatRealtimeNotifier _notifier;
    private readonly IRealtimeGroupManager _groups;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly IRoomStore _rooms;

    /// <summary>Initializes a new <see cref="OrganizationUnitService"/>.</summary>
    public OrganizationUnitService(
        IOrganizationUnitStore store,
        IChatRealtimeNotifier notifier,
        IRealtimeGroupManager groups,
        TimeProvider time,
        ILogger logger,
        IRoomStore rooms)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(rooms);

        _store = store;
        _notifier = notifier;
        _groups = groups;
        _time = time;
        _logger = logger;
        _rooms = rooms;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<OrganizationUnitRecord> Units)> ListUnitsAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, []);
        }

        IReadOnlyList<OrganizationUnitRecord> units = await _store.ListUnitsAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return (OpStatus.Ok, units);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid UnitId, RoomId RoomId)> UpsertUnitAsync(
        RequestContext context,
        Guid unitId,
        OrganizationUnitKind kind,
        string? name,
        CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, Guid.Empty, RoomId.Empty);
        }

        string? normalized = OrganizationUnitRules.NormalizeName(name);
        if (normalized is null)
        {
            return (OpStatus.Invalid, Guid.Empty, RoomId.Empty);
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (unitId == Guid.Empty)
        {
            if (!OrganizationUnitRules.IsValidKind(kind))
            {
                return (OpStatus.Invalid, Guid.Empty, RoomId.Empty);
            }

            OrganizationUnitMutationOutcome created = await _store
                .CreateUnitAsync(context.OrganizationId, context.MemberId, kind, normalized, now, ct)
                .ConfigureAwait(false);
            return (created.Status, created.UnitId, created.RoomId);
        }

        OrganizationUnitMutationOutcome renamed = await _store
            .RenameUnitAsync(context.OrganizationId, context.MemberId, unitId, normalized, now, ct)
            .ConfigureAwait(false);
        if (renamed.Status != OpStatus.Ok)
        {
            return (renamed.Status, Guid.Empty, RoomId.Empty);
        }

        foreach (MemberId memberId in renamed.AffectedMemberIds)
        {
            await this.SafeAsync(
                context.OrganizationId,
                renamed.UnitId,
                memberId,
                token => _notifier.PublishRoomListChangedAsync(
                    context.OrganizationId,
                    memberId,
                    renamed.RoomId,
                    RoomListChangeKind.MetadataUpdated,
                    metadataVersion: renamed.MetadataVersion,
                    ct: token),
                ct).ConfigureAwait(false);
        }

        return (OpStatus.Ok, renamed.UnitId, renamed.RoomId);
    }

    /// <inheritdoc />
    public async Task<OpStatus> DeleteUnitAsync(RequestContext context, Guid unitId, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        if (unitId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        OrganizationUnitMutationOutcome outcome = await _store
            .DeleteUnitAsync(context.OrganizationId, context.MemberId, unitId, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (outcome.Status != OpStatus.Ok)
        {
            return outcome.Status;
        }

        foreach (MemberId memberId in outcome.AffectedMemberIds)
        {
            await this.SafeAsync(
                context.OrganizationId,
                outcome.UnitId,
                memberId,
                async token =>
                {
                    await _groups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, memberId, outcome.RoomId, token).ConfigureAwait(false);
                    await _notifier.PublishRoomListChangedAsync(
                        context.OrganizationId,
                        memberId,
                        outcome.RoomId,
                        RoomListChangeKind.RoomDeleted,
                        ct: token).ConfigureAwait(false);
                },
                CancellationToken.None).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(
        RequestContext context,
        Guid unitId,
        CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, []);
        }

        if (unitId == Guid.Empty)
        {
            return (OpStatus.Invalid, []);
        }

        return await _store.ListUnitMembersAsync(context.OrganizationId, unitId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, int Added, int Removed)> ChangeUnitMembersAsync(
        RequestContext context,
        Guid unitId,
        IReadOnlyList<MemberId> addMemberIds,
        IReadOnlyList<MemberId> removeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(addMemberIds);
        ArgumentNullException.ThrowIfNull(removeMemberIds);

        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, 0, 0);
        }

        if (unitId == Guid.Empty || addMemberIds.Count + removeMemberIds.Count > OrganizationUnitRules.MaxAssignedMembers)
        {
            return (OpStatus.Invalid, 0, 0);
        }

        HashSet<MemberId> toAdd = [.. addMemberIds];
        HashSet<MemberId> toRemove = [.. removeMemberIds];
        if (toAdd.Contains(MemberId.Empty) || toRemove.Contains(MemberId.Empty) || toAdd.Overlaps(toRemove))
        {
            return (OpStatus.Invalid, 0, 0);
        }

        // One watch per member to add, opened before the write: which of them really join is known only after it.
        Dictionary<MemberId, IRoomGroupWatch> watches = new(toAdd.Count);
        try
        {
            foreach (MemberId memberId in toAdd)
            {
                watches[memberId] = _groups.WatchMemberRooms(context.OrganizationId, memberId);
            }

            OrganizationUnitMutationOutcome outcome = await _store
                .ChangeUnitMembersAsync(context.OrganizationId, context.MemberId, unitId, [.. toAdd], [.. toRemove], _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
            if (outcome.Status != OpStatus.Ok)
            {
                return (outcome.Status, 0, 0);
            }

            // Removals first: they must run even when the request is cancelled after the commit.
            foreach (MemberId memberId in outcome.RoomRemovedMemberIds)
            {
                await this.SafeAsync(
                    context.OrganizationId,
                    outcome.UnitId,
                    memberId,
                    async token =>
                    {
                        await _groups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, memberId, outcome.RoomId, token).ConfigureAwait(false);
                        await _notifier.PublishRoomListChangedAsync(
                            context.OrganizationId,
                            memberId,
                            outcome.RoomId,
                            RoomListChangeKind.Left,
                            ct: token).ConfigureAwait(false);
                    },
                    CancellationToken.None).ConfigureAwait(false);
            }

            foreach (MemberId memberId in outcome.RoomAddedMemberIds)
            {
                // The reconcile can also restore a missing room row of a member this command did not name.
                bool healed = !watches.TryGetValue(memberId, out IRoomGroupWatch? watch);
                if (watch is null)
                {
                    watch = _groups.WatchMemberRooms(context.OrganizationId, memberId);
                    watches[memberId] = watch;
                }

                await this.SafeAsync(
                    context.OrganizationId,
                    outcome.UnitId,
                    memberId,
                    async token =>
                    {
                        await _groups
                            .AddMemberAndSettleAsync(watch, _rooms, context.OrganizationId, memberId, outcome.RoomId, token)
                            .ConfigureAwait(false);

                        // A healed member's watch opened after the commit, so it cannot have seen a removal made since.
                        if (healed && await this.LeaveIfRemovedAsync(context.OrganizationId, memberId, outcome.RoomId).ConfigureAwait(false))
                        {
                            return;
                        }

                        await _notifier.PublishRoomListChangedAsync(
                            context.OrganizationId,
                            memberId,
                            outcome.RoomId,
                            RoomListChangeKind.Joined,
                            ct: token).ConfigureAwait(false);
                    },
                    ct).ConfigureAwait(false);
            }

            // One event however many members the command moved.
            if (outcome.RoomRemovedMemberIds.Count + outcome.RoomAddedMemberIds.Count > 0)
            {
                await _notifier
                    .PublishRoomMembersChangedAsync(context.OrganizationId, outcome.RoomId, context.ConnectionKey, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            foreach (ClosedRoomInvitation invitation in outcome.ClosedInvitations)
            {
                await this.SafeAsync(
                    context.OrganizationId,
                    outcome.UnitId,
                    invitation.InviteeId,
                    token => _notifier.PublishContactsChangedAsync(
                        context.OrganizationId,
                        invitation.InviteeId,
                        ContactsChangeKind.RoomInvitationUpdated,
                        invitation.InvitationId.Value,
                        token),
                    CancellationToken.None).ConfigureAwait(false);
            }

            return (OpStatus.Ok, outcome.Added, outcome.Removed);
        }
        finally
        {
            foreach (IRoomGroupWatch watch in watches.Values)
            {
                watch.Dispose();
            }
        }
    }

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.OrganizationUnitManage) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    private async Task<bool> LeaveIfRemovedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId)
    {
        IReadOnlyList<RoomId> rooms = await _rooms.ListActiveMemberRoomIdsAsync(organizationId, memberId, CancellationToken.None).ConfigureAwait(false);
        if (rooms.Contains(roomId))
        {
            return false;
        }

        await _groups.RemoveMemberFromRoomGroupAsync(organizationId, memberId, roomId, CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    private async Task SafeAsync(
        OrganizationId organizationId,
        Guid unitId,
        MemberId memberId,
        Func<CancellationToken, Task> action,
        CancellationToken ct)
    {
        try
        {
            await action(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Commit first, then fan out best effort: correctness comes from SyncRooms. Ids only, no names.
            _logger.OrganizationUnitRealtimeFanOutFailed(ex, organizationId.Value, unitId, memberId.Value);
        }
    }
}
