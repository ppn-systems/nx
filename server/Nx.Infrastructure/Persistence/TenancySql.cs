// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Infrastructure.Persistence;

/// <summary>SQL shared by every tenant-scoped store regardless of bounded context.</summary>
internal static class TenancySql
{
    public const string SetTenantOrganizationContext =
        "SELECT set_config('nx.organization_id', $1, true);";
}
