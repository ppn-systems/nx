// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Identity;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Handlers.Internal;

internal static class IdentityWireMapper
{
    public static bool TryParseRoleExpiries(long[]? unixMsArray, out IReadOnlyList<DateTimeOffset?>? parsed)
    {
        if (unixMsArray is null || unixMsArray.Length == 0)
        {
            parsed = null;
            return true;
        }

        DateTimeOffset?[] result = new DateTimeOffset?[unixMsArray.Length];
        for (int i = 0; i < unixMsArray.Length; i++)
        {
            long ms = unixMsArray[i];
            if (ms < 0)
            {
                parsed = null;
                return false;
            }

            result[i] = ms == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(ms);
        }

        parsed = result;
        return true;
    }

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
                AuthorityTier = role.AuthorityTier,
                IsSystem = role.IsSystem,
                Permissions = [.. role.Permissions],
                Inherits = [.. role.Inherits],
            };
        }

        return wireRoles;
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
                AvatarObjectId = member.AvatarObjectId?.Value ?? Guid.Empty,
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
