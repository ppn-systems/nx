// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nx.Satellites.Runtime.Internal;

namespace Nx.Satellites.Runtime.Hosting;

/// <summary>
/// The start-up decision of a connector about its database role: a role that row-level security does not bind is refused,
/// except in Development.
/// </summary>
public static class PrivilegedRoleGate
{
    /// <summary>Exit code of a connector that refuses its role (<c>EX_CONFIG</c>).</summary>
    public const int RefusedExitCode = 78;

    /// <summary>Returns whether the connector may run with the role, and logs why not or why nevertheless.</summary>
    public static bool Admits(ILogger logger, bool isDevelopment, string roleName, bool isSuperuser, bool bypassesRowLevelSecurity)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (!isSuperuser && !bypassesRowLevelSecurity)
        {
            return true;
        }

        if (!isDevelopment)
        {
            logger.PrivilegedRoleRefused(roleName, isSuperuser, bypassesRowLevelSecurity);
            return false;
        }

        logger.PrivilegedRoleAllowedInDevelopment(roleName, isSuperuser, bypassesRowLevelSecurity);
        return true;
    }
}
