// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Security;
using Nx.Domain.Identity;

namespace Nx.Handlers.Security;

internal static class PermissionLevelMapper
{
    public static PermissionLevel ToNalixLevel(EffectivePermissionSet permissions)
        => permissions.AuthorityTier switch
        {
            TransportAuthorityTier.Owner => PermissionLevel.OWNER,
            TransportAuthorityTier.SystemAdministrator => PermissionLevel.SYSTEM_ADMINISTRATOR,
            TransportAuthorityTier.TenantAdministrator => PermissionLevel.TENANT_ADMINISTRATOR,
            TransportAuthorityTier.Supervisor => PermissionLevel.SUPERVISOR,
            TransportAuthorityTier.User => PermissionLevel.USER,
            TransportAuthorityTier.ReadOnly => PermissionLevel.READ_ONLY,
            TransportAuthorityTier.Guest or _ => PermissionLevel.GUEST,
        };
}
