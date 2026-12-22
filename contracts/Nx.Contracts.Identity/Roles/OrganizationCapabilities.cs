// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Identity.Roles;

/// <summary>
/// Wire bitmask of organization-level capability add-ons granted to a member.
/// </summary>
[Flags]
public enum OrganizationCapabilities : ushort
{
    /// <summary>No extra capability add-ons.</summary>
    None = 0,

    /// <summary>Allows handling external customer conversations in omnichannel inbox.</summary>
    OmniAgent = 1 << 0,

    /// <summary>Allows supervising omnichannel queues and reassignments.</summary>
    OmniSupervisor = 1 << 1,

    /// <summary>Allows audited read-only oversee access.</summary>
    Oversee = 1 << 2,

    /// <summary>Allows exporting organization compliance archives.</summary>
    ComplianceExport = 1 << 3,
}
