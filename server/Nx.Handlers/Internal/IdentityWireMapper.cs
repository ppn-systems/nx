// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity;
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
}
