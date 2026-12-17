// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Security;
using Nx.Domain.Identity;

namespace Nx.Handlers.Security;

internal static class PermissionLevelMapper
{
    public static PermissionLevel ToNalixLevel(OrganizationRole role, OrganizationCapabilities capabilities)
        => role switch
        {
            OrganizationRole.Guest => PermissionLevel.GUEST,
            OrganizationRole.Member => (capabilities & (OrganizationCapabilities.OmniSupervisor | OrganizationCapabilities.Oversee)) != 0
                ? PermissionLevel.SUPERVISOR
                : PermissionLevel.USER,
            OrganizationRole.Admin or OrganizationRole.Owner => PermissionLevel.TENANT_ADMINISTRATOR,
            _ => PermissionLevel.GUEST,
        };
}
