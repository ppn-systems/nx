// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Rooms.Details;

/// <summary>
/// Active sub-pane inside the right-hand contextual conversation details drawer.
/// </summary>
public enum DetailsSubPane
{
    /// <summary>Main overview pane for Group or 1-1 conversation.</summary>
    Overview = 0,

    /// <summary>Group member list with Owner/Admin actions.</summary>
    Members = 1,

    /// <summary>Group management permissions and moderation settings.</summary>
    ManageGroup = 2,

    /// <summary>Group notes, pins, and reminder board.</summary>
    Board = 3,

    /// <summary>Shared photos and videos gallery.</summary>
    PhotosVideos = 4,

    /// <summary>Shared document files list.</summary>
    Files = 5,

    /// <summary>Shared links list.</summary>
    Links = 6,

    /// <summary>Mutual groups shared with a 1-1 colleague.</summary>
    MutualGroups = 7,

    /// <summary>In-conversation keyword, sender, and time-range search.</summary>
    SearchInChat = 8,
}
