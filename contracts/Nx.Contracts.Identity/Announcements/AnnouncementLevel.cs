// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Announcements;

/// <summary>How much an announcement asks of its readers. The numbers are stored.</summary>
public enum AnnouncementLevel : byte
{
    /// <summary>Not a level; refused.</summary>
    None = 0,

    /// <summary>Stands above the workspace until the member closes it.</summary>
    Normal = 1,

    /// <summary>Asks the member to confirm having read it, and is also sent as a push.</summary>
    Important = 2,
}
