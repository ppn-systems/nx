// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Identity.Members;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Audit.C2S;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Units;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;

namespace Nx.Handlers.Internal;

internal static class IdentityWireMapper
{
    public static bool TryToRoleGrants(RoleGrantWire[]? grants, out string[] slugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc)
    {
        if (grants is null || grants.Length == 0)
        {
            slugs = [];
            expiresAtUtc = null;
            return true;
        }

        string[] slugResult = new string[grants.Length];
        DateTimeOffset?[] expiryResult = new DateTimeOffset?[grants.Length];
        for (int i = 0; i < grants.Length; i++)
        {
            RoleGrantWire? grant = grants[i];
            if (grant is null || grant.ExpiresAtUnixMs < 0 || grant.ExpiresAtUnixMs > WireTimestamp.MaxUnixMs)
            {
                slugs = [];
                expiresAtUtc = null;
                return false;
            }

            slugResult[i] = grant.Slug;
            expiryResult[i] = grant.ExpiresAtUnixMs == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(grant.ExpiresAtUnixMs);
        }

        slugs = slugResult;
        expiresAtUtc = expiryResult;
        return true;
    }

    public static bool TryToMemberRoleGrants(RoleGrantWire[]? grants, out IReadOnlyList<MemberRoleGrant> result)
    {
        if (!TryToRoleGrants(grants, out string[] slugs, out IReadOnlyList<DateTimeOffset?>? expiresAtUtc))
        {
            result = [];
            return false;
        }

        MemberRoleGrant[] converted = new MemberRoleGrant[slugs.Length];
        for (int i = 0; i < converted.Length; i++)
        {
            converted[i] = new MemberRoleGrant(slugs[i], expiresAtUtc?[i]);
        }

        result = converted;
        return true;
    }

    public static SessionPrincipalWire ToPrincipalWire(Guid organizationId, Guid memberId, Guid deviceSessionId, string displayName, string organizationName, StorageObjectId? organizationLogoObjectId, EffectivePermissionSet permissions)
        => new()
        {
            OrganizationId = organizationId,
            MemberId = memberId,
            DeviceSessionId = deviceSessionId,
            DisplayName = displayName,
            EffectivePermissions = [.. permissions.FlattenedPermissions],
            IsOrganizationAdmin = permissions.IsOrganizationAdminOrOwner,
            OrganizationName = organizationName,
            OrganizationLogoObjectId = organizationLogoObjectId?.Value ?? Guid.Empty,
        };

    public static OrganizationRoleDefinitionWire[] ToWireRoles(IReadOnlyList<OrganizationRoleDefinition> roles)
    {
        OrganizationRoleDefinitionWire[] wireRoles = new OrganizationRoleDefinitionWire[roles.Count];
        for (int i = 0; i < roles.Count; i++)
        {
            OrganizationRoleDefinition role = roles[i];
            wireRoles[i] = new OrganizationRoleDefinitionWire
            {
                RoleId = role.Id.Value,
                Slug = role.Slug,
                DisplayName = role.DisplayName,
                Priority = role.Priority,
                IsSystem = role.IsSystem,
                Permissions = [.. role.Permissions],
                Inherits = [.. role.Inherits],
                Revision = role.Revision,
            };
        }

        return wireRoles;
    }

    public static OrganizationUnitWire[] ToWireOrganizationUnits(IReadOnlyList<OrganizationUnitRecord> units)
    {
        OrganizationUnitWire[] wires = new OrganizationUnitWire[units.Count];
        for (int i = 0; i < units.Count; i++)
        {
            OrganizationUnitRecord unit = units[i];
            wires[i] = new OrganizationUnitWire
            {
                UnitId = unit.UnitId,
                Kind = unit.Kind,
                Name = unit.Name,
                RoomId = unit.RoomId.Value,
                MemberCount = unit.MemberCount,
            };
        }

        return wires;
    }

    public static Guid[] ToWireMemberIds(IReadOnlyList<MemberId> memberIds)
    {
        Guid[] ids = new Guid[memberIds.Count];
        for (int i = 0; i < memberIds.Count; i++)
        {
            ids[i] = memberIds[i].Value;
        }

        return ids;
    }

    public static bool TryToAuditLogQuery(ListAuditLog packet, out AuditLogQuery query)
    {
        query = new AuditLogQuery();
        if (packet.FromUnixMs < 0 || packet.FromUnixMs > WireTimestamp.MaxUnixMs || packet.ToUnixMs < 0 || packet.ToUnixMs > WireTimestamp.MaxUnixMs)
        {
            return false;
        }

        query = new AuditLogQuery
        {
            ActorMemberId = packet.ActorMemberId == Guid.Empty ? null : new MemberId(packet.ActorMemberId),
            Actions = packet.Actions,
            TargetMemberId = packet.TargetMemberId == Guid.Empty ? null : new MemberId(packet.TargetMemberId),
            FromUtc = packet.FromUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(packet.FromUnixMs) : null,
            ToUtc = packet.ToUnixMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(packet.ToUnixMs) : null,
            BeforeId = packet.BeforeId == Guid.Empty ? null : packet.BeforeId,
            AfterId = packet.AfterId == Guid.Empty ? null : packet.AfterId,
            Limit = packet.Limit,
        };
        return true;
    }

    public static AuditEntryWire[] ToWireAuditEntries(IReadOnlyList<AuditLogListItem> items)
    {
        AuditEntryWire[] wire = new AuditEntryWire[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            AuditLogEntry e = items[i].Entry;
            wire[i] = new AuditEntryWire
            {
                Id = e.Id,
                CreatedAtUnixMs = e.CreatedAt.ToUnixTimeMilliseconds(),
                Action = e.Action,
                ActorMemberId = e.ActorMemberId?.Value ?? Guid.Empty,
                ActorDisplayName = items[i].ActorDisplayName,
                TargetKind = e.TargetKind,
                TargetId = e.TargetId ?? Guid.Empty,
                TargetMemberId = e.TargetMemberId?.Value ?? Guid.Empty,
                TargetDisplayName = items[i].TargetMemberDisplayName,
                Detail = e.DetailJson ?? string.Empty,
            };
        }

        return wire;
    }

    public static OrganizationMemberWire[] ToWireMembers(IReadOnlyList<MemberRecord> members)
    {
        if (members.Count == 0)
        {
            return [];
        }

        OrganizationMemberWire[] wires = new OrganizationMemberWire[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            MemberRecord member = members[i];
            wires[i] = new OrganizationMemberWire
            {
                MemberId = member.Id.Value,
                DisplayName = member.DisplayName,
                Email = member.EmailNormalized ?? string.Empty,
            };
        }

        return wires;
    }

    public static AdminMemberWire[] ToWireAdminMembers(IReadOnlyList<AdminMemberRow> rows)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        AdminMemberWire[] wires = new AdminMemberWire[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            AdminMemberRow row = rows[i];
            RoleGrantWire[] grants = new RoleGrantWire[row.RoleGrants.Count];
            for (int j = 0; j < grants.Length; j++)
            {
                MemberRoleGrant grant = row.RoleGrants[j];
                grants[j] = new RoleGrantWire
                {
                    Slug = grant.Slug,
                    ExpiresAtUnixMs = grant.ExpiresAtUtc?.ToUnixTimeMilliseconds() ?? 0,
                };
            }

            wires[i] = new AdminMemberWire
            {
                MemberId = row.Id.Value,
                DisplayName = row.DisplayName,
                Email = row.EmailNormalized ?? string.Empty,
                Status = row.Status,
                MustChangePassword = row.MustChangePassword,
                RoleGrants = grants,
                LastSeenAtUnixMs = row.LastSeenAt?.ToUnixTimeMilliseconds() ?? 0,
                CreatedAtUnixMs = row.CreatedAt.ToUnixTimeMilliseconds(),
                ActiveSessionCount = row.ActiveSessionCount,
            };
        }

        return wires;
    }

    public static DeviceSessionWire[] ToWireDeviceSessions(IReadOnlyList<DeviceSessionRecord> sessions, DeviceSessionId currentSessionId)
    {
        if (sessions.Count == 0)
        {
            return [];
        }

        DeviceSessionWire[] wires = new DeviceSessionWire[sessions.Count];
        for (int i = 0; i < sessions.Count; i++)
        {
            DeviceSessionRecord session = sessions[i];
            wires[i] = new DeviceSessionWire
            {
                DeviceSessionId = session.Id.Value,
                DeviceName = session.DeviceName,
                CreatedAtUnixMs = session.CreatedAt.ToUnixTimeMilliseconds(),
                LastSeenAtUnixMs = session.LastSeenAt.ToUnixTimeMilliseconds(),
                IsCurrent = !currentSessionId.IsEmpty && session.Id == currentSessionId,
            };
        }

        return wires;
    }

    public static UpdateOwnProfileCommand ToUpdateProfileCommand(UpdateOwnProfile packet)
        => new()
        {
            DisplayName = packet.DisplayName,
            BioDescription = packet.BioDescription,
            Gender = packet.Gender,
            BirthDay = packet.BirthDay,
            BirthMonth = packet.BirthMonth,
            BirthYear = packet.BirthYear,
            PhoneNumber = packet.PhoneNumber,
            AvatarObjectId = packet.AvatarObjectId == Guid.Empty ? null : new StorageObjectId(packet.AvatarObjectId),
            CoverObjectId = packet.CoverObjectId == Guid.Empty ? null : new StorageObjectId(packet.CoverObjectId),
        };

    public static MemberProfileWire ToWireProfile(MemberRecord member)
        => new()
        {
            MemberId = member.Id.Value,
            DisplayName = member.DisplayName,
            Email = member.EmailNormalized ?? string.Empty,
            PhoneNumber = member.PhoneNumber,
            BioDescription = member.BioDescription,
            Gender = member.Gender,
            BirthDay = member.BirthDay,
            BirthMonth = member.BirthMonth,
            BirthYear = member.BirthYear,
            AvatarObjectId = member.AvatarObjectId?.Value ?? Guid.Empty,
            CoverObjectId = member.CoverObjectId?.Value ?? Guid.Empty,
        };
}
