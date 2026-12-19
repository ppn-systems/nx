// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Internal;
using Nx.Contracts.Chat;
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

    /// <summary>Initializes a new <see cref="OrganizationUnitService"/>.</summary>
    public OrganizationUnitService(
        IOrganizationUnitStore store,
        IChatRealtimeNotifier notifier,
        IRealtimeGroupManager groups,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        this._store = store;
        this._notifier = notifier;
        this._groups = groups;
        this._time = time;
        this._logger = logger;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, IReadOnlyList<OrganizationUnitRecord> Units)> ListUnitsAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, []);
        }

        IReadOnlyList<OrganizationUnitRecord> units = await this._store.ListUnitsAsync(context.OrganizationId, ct).ConfigureAwait(false);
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

        DateTimeOffset now = this._time.GetUtcNow();
        if (unitId == Guid.Empty)
        {
            if (!OrganizationUnitRules.IsValidKind(kind))
            {
                return (OpStatus.Invalid, Guid.Empty, RoomId.Empty);
            }

            OrganizationUnitMutationOutcome created = await this._store
                .CreateUnitAsync(context.OrganizationId, context.MemberId, kind, normalized, now, ct)
                .ConfigureAwait(false);
            return (created.Status, created.UnitId, created.RoomId);
        }

        OrganizationUnitMutationOutcome renamed = await this._store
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
                token => this._notifier.PublishRoomListChangedAsync(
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

        OrganizationUnitMutationOutcome outcome = await this._store
            .DeleteUnitAsync(context.OrganizationId, context.MemberId, unitId, this._time.GetUtcNow(), ct)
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
                    await this._groups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, memberId, outcome.RoomId, token).ConfigureAwait(false);
                    await this._notifier.PublishRoomListChangedAsync(
                        context.OrganizationId,
                        memberId,
                        outcome.RoomId,
                        RoomListChangeKind.RoomDeleted,
                        ct: token).ConfigureAwait(false);
                },
                ct).ConfigureAwait(false);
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

        return await this._store.ListUnitMembersAsync(context.OrganizationId, unitId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, int Added, int Removed)> SetUnitMembersAsync(
        RequestContext context,
        Guid unitId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);

        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return (guard, 0, 0);
        }

        if (unitId == Guid.Empty || memberIds.Count > OrganizationUnitRules.MaxAssignedMembers)
        {
            return (OpStatus.Invalid, 0, 0);
        }

        HashSet<MemberId> distinct = new(memberIds.Count);
        foreach (MemberId memberId in memberIds)
        {
            if (memberId.IsEmpty)
            {
                return (OpStatus.Invalid, 0, 0);
            }

            _ = distinct.Add(memberId);
        }

        OrganizationUnitMutationOutcome outcome = await this._store
            .SetUnitMembersAsync(context.OrganizationId, context.MemberId, unitId, [.. distinct], this._time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        if (outcome.Status != OpStatus.Ok)
        {
            return (outcome.Status, 0, 0);
        }

        foreach (MemberId memberId in outcome.RoomAddedMemberIds)
        {
            await this.SafeAsync(
                context.OrganizationId,
                outcome.UnitId,
                memberId,
                async token =>
                {
                    await this._groups.AddMemberToRoomGroupAsync(context.OrganizationId, memberId, outcome.RoomId, token).ConfigureAwait(false);
                    await this._notifier.PublishRoomListChangedAsync(
                        context.OrganizationId,
                        memberId,
                        outcome.RoomId,
                        RoomListChangeKind.Joined,
                        ct: token).ConfigureAwait(false);
                },
                ct).ConfigureAwait(false);
        }

        foreach (MemberId memberId in outcome.RoomRemovedMemberIds)
        {
            await this.SafeAsync(
                context.OrganizationId,
                outcome.UnitId,
                memberId,
                async token =>
                {
                    await this._groups.RemoveMemberFromRoomGroupAsync(context.OrganizationId, memberId, outcome.RoomId, token).ConfigureAwait(false);
                    await this._notifier.PublishRoomListChangedAsync(
                        context.OrganizationId,
                        memberId,
                        outcome.RoomId,
                        RoomListChangeKind.Left,
                        ct: token).ConfigureAwait(false);
                },
                ct).ConfigureAwait(false);
        }

        return (OpStatus.Ok, outcome.Added, outcome.Removed);
    }

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.OrganizationUnitManage) ? OpStatus.Ok : OpStatus.Forbidden;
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
            this._logger.OrganizationUnitRealtimeFanOutFailed(ex, organizationId.Value, unitId, memberId.Value);
        }
    }
}
