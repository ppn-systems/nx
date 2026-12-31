// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Server.TestDoubles.Chat;

namespace Nx.Server.TestDoubles.Identity;

/// <summary>
/// DB-free <see cref="IOrganizationUnitStore"/> over <see cref="InMemoryChatStore"/> with the same exact-reconcile semantics as the
/// PostgreSQL store: one lock, assignments are the only source of managed room membership.
/// </summary>
public sealed class InMemoryOrganizationUnitStore : IOrganizationUnitStore
{
    private sealed record Unit(Guid Id, OrganizationUnitKind Kind, string Name, RoomId RoomId);

    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryChatStore _chat;
    private readonly IMemberDirectoryReader _members;
    private readonly Dictionary<(OrganizationId Organization, Guid Unit), Unit> _units = [];
    private readonly Dictionary<(OrganizationId Organization, Guid Unit), HashSet<MemberId>> _assignments = [];
    private readonly List<AuditLogEntry> _audit = [];

    /// <summary>Initializes a new <see cref="InMemoryOrganizationUnitStore"/>.</summary>
    public InMemoryOrganizationUnitStore(InMemoryChatStore chat, IMemberDirectoryReader members)
    {
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(members);
        this._chat = chat;
        this._members = members;
    }

    /// <summary>Gets a snapshot of every audit row written by this store.</summary>
    public IReadOnlyList<AuditLogEntry> AuditEntries
    {
        get
        {
            lock (this._gate)
            {
                return [.. this._audit];
            }
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OrganizationUnitRecord>> ListUnitsAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        _ = ct;
        lock (this._gate)
        {
            IReadOnlyList<OrganizationUnitRecord> list =
            [
                .. this._units
                    .Where(u => u.Key.Organization == organizationId)
                    .Select(u => new OrganizationUnitRecord(organizationId, u.Value.Id, u.Value.Kind, u.Value.Name, u.Value.RoomId, this._assignments[u.Key].Count))
                    .OrderBy(u => (byte)u.Kind)
                    .ThenBy(u => u.Name.ToLowerInvariant(), StringComparer.Ordinal),
            ];
            return Task.FromResult(list);
        }
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<MemberId> MemberIds)> ListUnitMembersAsync(OrganizationId organizationId, Guid unitId, CancellationToken ct = default)
    {
        _ = ct;
        lock (this._gate)
        {
            if (!this._units.ContainsKey((organizationId, unitId)))
            {
                return Task.FromResult<(OpStatus, IReadOnlyList<MemberId>)>((OpStatus.NotFound, []));
            }

            IReadOnlyList<MemberId> ids = [.. this._assignments[(organizationId, unitId)].OrderBy(m => m.Value)];
            return Task.FromResult((OpStatus.Ok, ids));
        }
    }

    /// <inheritdoc />
    public Task<OrganizationUnitMutationOutcome> CreateUnitAsync(OrganizationId organizationId, MemberId actorId, OrganizationUnitKind kind, string name, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        _ = ct;
        lock (this._gate)
        {
            if (this._units.Any(u => u.Key.Organization == organizationId && u.Value.Kind == kind && string.Equals(u.Value.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return Task.FromResult(OrganizationUnitMutationOutcome.Failed(OpStatus.Conflict));
            }

            Guid unitId = Guid.CreateVersion7();
            RoomId roomId = RoomId.NewVersion7();
            this._chat.SeedRoom(new RoomRecord
            {
                OrganizationId = organizationId,
                Id = roomId,
                Kind = RoomKind.PrivateChannel,
                Name = name,
                ManagedSource = OrganizationUnitRules.ManagedSourceFor(kind),
                MetadataVersion = 1,
                CreatedBy = actorId,
                CreatedAt = nowUtc,
            });
            this._units[(organizationId, unitId)] = new Unit(unitId, kind, name, roomId);
            this._assignments[(organizationId, unitId)] = [];
            this._audit.Add(AuditLogEntry.Create(
                organizationId,
                actorId,
                AuditAction.OrganizationUnitCreated,
                nowUtc,
                detailJson: string.Create(CultureInfo.InvariantCulture, $"{{\"kind\":{(int)kind}}}"),
                targetKind: AuditTargetKind.OrganizationUnit,
                targetId: unitId));
            return Task.FromResult(new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, roomId, 0, 0, [], [], [], 1));
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationUnitMutationOutcome> RenameUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, string name, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        Unit unit;
        lock (this._gate)
        {
            if (!this._units.TryGetValue((organizationId, unitId), out Unit? found))
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            unit = found;
            if (string.Equals(unit.Name, name, StringComparison.Ordinal))
            {
                return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, unit.RoomId, 0, 0, [], [], [], 0);
            }

            if (this._units.Any(u => u.Key.Organization == organizationId && u.Key.Unit != unitId && u.Value.Kind == unit.Kind && string.Equals(u.Value.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.Conflict);
            }
        }

        RoomRecord? room = await this._chat.GetRoomAsync(organizationId, unit.RoomId, ct).ConfigureAwait(false);
        IReadOnlyList<RoomMemberRecord> members = await this._chat.ListRoomMembersAsync(organizationId, unit.RoomId, ct).ConfigureAwait(false);
        lock (this._gate)
        {
            RoomRecord renamed = room! with { Name = name, MetadataVersion = room.MetadataVersion + 1 };
            this._chat.SeedRoom(renamed);
            this._units[(organizationId, unitId)] = unit with { Name = name };
            this._audit.Add(AuditLogEntry.Create(organizationId, actorId, AuditAction.OrganizationUnitUpdated, nowUtc, targetKind: AuditTargetKind.OrganizationUnit, targetId: unitId));
            return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, unit.RoomId, 0, 0, [], [], [.. members.Select(m => m.MemberId)], renamed.MetadataVersion);
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationUnitMutationOutcome> ChangeUnitMembersAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, IReadOnlyList<MemberId> addMemberIds, IReadOnlyList<MemberId> removeMemberIds, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(addMemberIds);
        ArgumentNullException.ThrowIfNull(removeMemberIds);
        HashSet<MemberId> toAssign = [.. addMemberIds];
        HashSet<MemberId> toUnassign = [.. removeMemberIds];

        Unit? unit;
        HashSet<MemberId>? current;
        lock (this._gate)
        {
            if (!this._units.TryGetValue((organizationId, unitId), out unit))
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }

            current = this._assignments[(organizationId, unitId)];
        }

        foreach (MemberId memberId in toAssign)
        {
            MemberRecord? member = await this._members.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false);
            bool alreadyAssigned;
            lock (this._gate)
            {
                alreadyAssigned = current.Contains(memberId);
            }

            if (member is null || (!alreadyAssigned && member.Status != MemberStatus.Invited && member.Status != MemberStatus.Active))
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.Invalid);
            }
        }

        // The set the unit will hold, which the room is then reconciled with.
        HashSet<MemberId> desired;
        lock (this._gate)
        {
            desired = [.. current];
        }

        desired.ExceptWith(toUnassign);
        int sizeWithoutAdded = desired.Count;
        desired.UnionWith(toAssign);
        if (desired.Count > sizeWithoutAdded && desired.Count > OrganizationUnitRules.MaxAssignedMembers)
        {
            return OrganizationUnitMutationOutcome.Failed(OpStatus.Invalid);
        }

        IReadOnlyList<RoomMemberRecord> roomMembers = await this._chat.ListRoomMembersAsync(organizationId, unit.RoomId, ct).ConfigureAwait(false);
        List<MemberId> roomRemoved = [.. roomMembers.Select(m => m.MemberId).Where(m => !desired.Contains(m))];
        List<ClosedRoomInvitation> closed = [];
        foreach (MemberId memberId in roomRemoved)
        {
            (bool _, RoomInvitationId cancelled) = await this._chat.LeaveRoomAsync(organizationId, unit.RoomId, memberId, ct).ConfigureAwait(false);
            if (!cancelled.IsEmpty)
            {
                closed.Add(new ClosedRoomInvitation(memberId, cancelled));
            }
        }

        List<MemberId> toAdd = [.. desired.Where(m => roomMembers.All(r => r.MemberId != m))];
        (IReadOnlyList<MemberId> roomAdded, IReadOnlyList<ClosedRoomInvitation> settled) =
            await this._chat.AddRoomMembersAsync(organizationId, unit.RoomId, toAdd, nowUtc, ct).ConfigureAwait(false);
        closed.AddRange(settled);

        lock (this._gate)
        {
            int removed = current.RemoveWhere(m => !desired.Contains(m));
            int added = 0;
            foreach (MemberId memberId in desired)
            {
                if (current.Add(memberId))
                {
                    added++;
                }
            }

            if (added + removed + roomAdded.Count + roomRemoved.Count > 0)
            {
                this._audit.Add(AuditLogEntry.Create(
                    organizationId,
                    actorId,
                    AuditAction.OrganizationUnitMembersChanged,
                    nowUtc,
                    detailJson: string.Create(CultureInfo.InvariantCulture, $"{{\"added\":{added},\"removed\":{removed},\"roomAdded\":{roomAdded.Count},\"roomRemoved\":{roomRemoved.Count}}}"),
                    targetKind: AuditTargetKind.OrganizationUnit,
                    targetId: unitId));
            }

            return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, unit.RoomId, added, removed, roomAdded, roomRemoved, [], 0) { ClosedInvitations = closed };
        }
    }

    /// <inheritdoc />
    public async Task<OrganizationUnitMutationOutcome> DeleteUnitAsync(OrganizationId organizationId, MemberId actorId, Guid unitId, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        Unit? unit;
        lock (this._gate)
        {
            if (!this._units.TryGetValue((organizationId, unitId), out unit))
            {
                return OrganizationUnitMutationOutcome.Failed(OpStatus.NotFound);
            }
        }

        RoomRecord? room = await this._chat.GetRoomAsync(organizationId, unit.RoomId, ct).ConfigureAwait(false);
        IReadOnlyList<RoomMemberRecord> members = await this._chat.ListRoomMembersAsync(organizationId, unit.RoomId, ct).ConfigureAwait(false);
        lock (this._gate)
        {
            this._chat.SeedRoom(room! with { ArchivedAt = nowUtc, MetadataVersion = room.MetadataVersion + 1 });
            _ = this._units.Remove((organizationId, unitId));
            _ = this._assignments.Remove((organizationId, unitId));
            this._audit.Add(AuditLogEntry.Create(organizationId, actorId, AuditAction.OrganizationUnitDeleted, nowUtc, targetKind: AuditTargetKind.OrganizationUnit, targetId: unitId));
            return new OrganizationUnitMutationOutcome(OpStatus.Ok, unitId, unit.RoomId, 0, 0, [], [], [.. members.Select(m => m.MemberId)], 0);
        }
    }
}
