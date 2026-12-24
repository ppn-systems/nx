// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Server.TestDoubles;

/// <summary>Channel administration: the same policy and effects as the PostgreSQL store, without the audit log.</summary>
public sealed partial class InMemoryChatStore : IRoomAdministrationStore
{
    public async Task<IReadOnlyList<AdministeredRoomRecord>> ListRoomsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        AdministeredRoomQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        List<(RoomRecord Room, List<MemberId> Owners, DateTimeOffset LastActivity, bool IsCallerMember)> found = [];
        lock (_gate)
        {
            foreach (RoomRecord room in _rooms.Values.Where(r => r.OrganizationId == organizationId))
            {
                if (RoomAdministrationPolicy.ResolveRoom(room) != OpStatus.Ok
                    || (query.Kind == AdministeredRoomKindFilter.Public && room.Kind != RoomKind.PublicChannel)
                    || (query.Kind == AdministeredRoomKindFilter.Private && room.Kind != RoomKind.PrivateChannel)
                    || !(room.Name ?? string.Empty).Contains(query.NameQuery, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                MessageRecord? latest = _messages[(organizationId, room.Id)].Where(static m => m.Kind == MessageKind.User).MaxBy(static m => m.RoomSeq);
                found.Add((
                    room,
                    [.. _members.Values.Where(m => m.OrganizationId == organizationId && m.RoomId == room.Id && m.Role == RoomMemberRole.Owner).Select(static m => m.MemberId)],
                    latest?.CreatedAt ?? room.CreatedAt,
                    _members.ContainsKey((organizationId, room.Id, callerId))));
            }
        }

        List<AdministeredRoomRecord> rooms = [];
        foreach ((RoomRecord room, List<MemberId> owners, DateTimeOffset lastActivity, bool isCallerMember) in found
            .OrderBy(static r => r.Room.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static r => r.Room.Id.Value))
        {
            List<string> names = [];
            foreach (MemberId ownerId in owners)
            {
                MemberRecord? member = await _memberDirectory.GetMemberAsync(organizationId, ownerId, ct).ConfigureAwait(false);
                if (member is { Status: MemberStatus.Active })
                {
                    names.Add(member.DisplayName);
                }
            }

            if ((query.Filter.HasFlag(AdministeredRoomFilter.WithoutOwner) && names.Count > 0)
                || (query.Filter.HasFlag(AdministeredRoomFilter.Inactive) && lastActivity >= query.InactiveBefore)
                || (query.Filter.HasFlag(AdministeredRoomFilter.Closed) && room.ClosedAt is null))
            {
                continue;
            }

            rooms.Add(new AdministeredRoomRecord
            {
                RoomId = room.Id,
                Kind = room.Kind,
                Name = room.Name ?? string.Empty,
                MemberCount = room.MemberCount,
                OwnerCount = names.Count,
                OwnerNames = [.. names.Order(StringComparer.Ordinal).Take(3)],
                LastActivityAt = lastActivity,
                CreatedAt = room.CreatedAt,
                IsClosed = room.ClosedAt is not null,
                IsManaged = room.ManagedSource is not null,
                IsCallerMember = isCallerMember,
            });
        }

        int start = query.AfterRoomId.IsEmpty ? 0 : rooms.FindIndex(r => r.RoomId == query.AfterRoomId) + 1;
        return [.. rooms.Skip(start).Take(query.Limit + 1)];
    }

    public async Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members)> ListMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        string nameQuery,
        MemberId afterMemberId,
        RoomMemberRole afterRole,
        int limit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        OpStatus access;
        lock (_gate)
        {
            access = RoomAdministrationPolicy.ResolveRoom(this.FindRoomLocked(organizationId, roomId));
        }

        if (access != OpStatus.Ok)
        {
            return (access, []);
        }

        // The room store's double makes names up; a search needs the real ones.
        List<RoomMemberSummaryRecord> members = [];
        foreach (RoomMemberSummaryRecord member in await this.ListRoomMemberSummariesAsync(organizationId, roomId, ct).ConfigureAwait(false))
        {
            MemberRecord? named = await _memberDirectory.GetMemberAsync(organizationId, member.MemberId, ct).ConfigureAwait(false);
            members.Add(named is null ? member : member with { DisplayName = named.DisplayName });
        }

        MemberRecord? last = afterMemberId.IsEmpty
            ? null
            : await _memberDirectory.GetMemberAsync(organizationId, afterMemberId, ct).ConfigureAwait(false);
        if (!afterMemberId.IsEmpty && last is null)
        {
            return (OpStatus.Ok, []);
        }

        (int, string, Guid) after = last is null ? default : (-(int)afterRole, Fold(last.DisplayName), afterMemberId.Value);
        return (OpStatus.Ok,
        [
            .. members
                .Select(static m => (Member: m, Key: (-(int)m.Role, Name: Fold(m.DisplayName), m.MemberId.Value)))
                .Where(m => m.Key.Name.Contains(Fold(nameQuery), StringComparison.Ordinal) && (last is null || m.Key.CompareTo(after) > 0))
                .OrderBy(static m => m.Key)
                .Select(static m => m.Member)
                .Take(limit + 1),
        ]);
    }

    public Task<AdministeredRoomChange> SetRoleAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        MemberId targetId,
        RoomMemberRole role,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            RoomRecord? room = this.FindRoomLocked(organizationId, roomId);
            _ = _members.TryGetValue((organizationId, roomId, targetId), out RoomMemberRecord? target);
            OpStatus access = RoomAdministrationPolicy.ResolveSetRole(room, target, role);
            if (access != OpStatus.Ok)
            {
                return Task.FromResult(AdministeredRoomChange.Refused(access));
            }

            if (!RoomAdministrationPolicy.ChangesRole(target!.Role, role))
            {
                return Task.FromResult(new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room!.MetadataVersion });
            }

            if (role == RoomMemberRole.Owner && RoomAdministrationPolicy.RaisesHistoryFloor(room!))
            {
                this.RaiseHistoryFloorLocked(room!);
            }

            _members[(organizationId, roomId, targetId)] = target with { Role = role };
            string code = role == RoomMemberRole.Owner
                ? RoomSystemEventCodes.AdministratorAppointedOwner
                : RoomSystemEventCodes.AdministratorRemovedOwner;
            return Task.FromResult(new AdministeredRoomChange
            {
                Status = OpStatus.Ok,
                MetadataVersion = room!.MetadataVersion,
                Affected = [targetId],
                Event = this.AppendEventLocked(organizationId, roomId, actorId, code, nowUtc),
            });
        }
    }

    public async Task<AdministeredRoomChange> AddMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberIds);
        RoomRecord? room;
        lock (_gate)
        {
            room = this.FindRoomLocked(organizationId, roomId);
            OpStatus access = RoomAdministrationPolicy.ResolveAddMembers(room, actorId, [.. memberIds]);
            if (access != OpStatus.Ok)
            {
                return AdministeredRoomChange.Refused(access);
            }

            // The real store raises the floor in the adding transaction, which commits only when somebody is new.
            if (RoomAdministrationPolicy.RaisesHistoryFloor(room!)
                && memberIds.Any(id => !_members.ContainsKey((organizationId, roomId, id))))
            {
                this.RaiseHistoryFloorLocked(room!);
            }
        }

        (IReadOnlyList<MemberId> added, IReadOnlyList<ClosedRoomInvitation> settled) = await this
            .AddRoomMembersAsync(organizationId, roomId, memberIds, nowUtc, ct)
            .ConfigureAwait(false);
        lock (_gate)
        {
            if (added.Count == 0)
            {
                return new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room!.MetadataVersion };
            }

            return new AdministeredRoomChange
            {
                Status = OpStatus.Ok,
                MetadataVersion = room!.MetadataVersion,
                Affected = added,
                Event = this.AppendEventLocked(organizationId, roomId, actorId, RoomSystemEventCodes.AdministratorAddedMembers, nowUtc),
                SettledInvitations = settled,
            };
        }
    }

    public async Task<AdministeredRoomChange> RemoveMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        MemberId targetId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        RoomRecord? room;
        lock (_gate)
        {
            room = this.FindRoomLocked(organizationId, roomId);
            OpStatus access = RoomAdministrationPolicy.ResolveRemoveMember(room, actorId, targetId);
            if (access != OpStatus.Ok)
            {
                return AdministeredRoomChange.Refused(access);
            }
        }

        (bool removed, RoomInvitationId cancelled) = await this.LeaveRoomAsync(organizationId, roomId, targetId, ct).ConfigureAwait(false);
        if (!removed)
        {
            return AdministeredRoomChange.Refused(OpStatus.NotFound);
        }

        lock (_gate)
        {
            return new AdministeredRoomChange
            {
                Status = OpStatus.Ok,
                MetadataVersion = room!.MetadataVersion,
                Affected = [targetId],
                Event = this.AppendEventLocked(organizationId, roomId, actorId, RoomSystemEventCodes.AdministratorRemovedMember, nowUtc),
                CancelledInvitationId = cancelled,
            };
        }
    }

    public Task<AdministeredRoomChange> SetClosedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        bool isClosed,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            RoomRecord? room = this.FindRoomLocked(organizationId, roomId);
            OpStatus access = RoomAdministrationPolicy.ResolveSetClosed(room);
            if (access != OpStatus.Ok)
            {
                return Task.FromResult(AdministeredRoomChange.Refused(access));
            }

            if ((room!.ClosedAt is not null) == isClosed)
            {
                return Task.FromResult(new AdministeredRoomChange { Status = OpStatus.Ok, MetadataVersion = room.MetadataVersion });
            }

            _rooms[(organizationId, roomId)] = room with
            {
                ClosedAt = isClosed ? nowUtc : null,
                MetadataVersion = room.MetadataVersion + 1,
            };
            string code = isClosed ? RoomSystemEventCodes.AdministratorClosedRoom : RoomSystemEventCodes.AdministratorReopenedRoom;
            return Task.FromResult(new AdministeredRoomChange
            {
                Status = OpStatus.Ok,
                MetadataVersion = room.MetadataVersion + 1,
                Event = this.AppendEventLocked(organizationId, roomId, actorId, code, nowUtc),
            });
        }
    }

    private RoomRecord? FindRoomLocked(OrganizationId organizationId, RoomId roomId)
        => _rooms.TryGetValue((organizationId, roomId), out RoomRecord? room) ? room : null;

    private MessageRecord AppendEventLocked(OrganizationId organizationId, RoomId roomId, MemberId actorId, string code, DateTimeOffset nowUtc)
    {
        RoomRecord room = _rooms[(organizationId, roomId)];
        long seq = room.LastSeq + 1;
        _rooms[(organizationId, roomId)] = room with { LastSeq = seq };
        MessageRecord message = new()
        {
            OrganizationId = organizationId,
            Id = MessageId.NewVersion7(),
            RoomId = roomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = actorId,
            Kind = MessageKind.System,
            Body = code,
            CreatedAt = nowUtc,
        };
        _messages[(organizationId, roomId)].Add(message);
        return message;
    }

    private void RaiseHistoryFloorLocked(RoomRecord room)
        => _historyFloors[(room.OrganizationId, room.Id)] =
            Math.Max(_historyFloors.GetValueOrDefault((room.OrganizationId, room.Id)), room.LastSeq);
}
