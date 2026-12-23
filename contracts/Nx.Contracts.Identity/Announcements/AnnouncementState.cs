// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Announcements;

/// <summary>Where an announcement is in its life, as the server's clock sees it.</summary>
public enum AnnouncementState : byte
{
    /// <summary>Not a state.</summary>
    None = 0,

    /// <summary>Its start lies in the future; it can still be corrected.</summary>
    Planned = 1,

    /// <summary>Members see it now.</summary>
    Active = 2,

    /// <summary>Its end has passed.</summary>
    Ended = 3,

    /// <summary>An administrator withdrew it.</summary>
    Withdrawn = 4,
}
