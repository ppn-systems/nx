// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Identity;

/// <summary>
/// Organization-level capability add-ons assignable to members.
/// </summary>
[Flags]
public enum OrganizationCapabilities : ushort
{
    /// <summary>No capability add-ons.</summary>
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
