// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>The announcements of the signed-in member's organization.</summary>
public interface IAnnouncementWorkspaceSession
{
    /// <summary>Raised when the list may differ: a change on the server, or a new connection.</summary>
    event Action? AnnouncementsChanged;

    /// <summary>Asks for the announcements running now.</summary>
    Task<(OpStatus Status, IReadOnlyList<AnnouncementItem> Announcements)> ListAnnouncementsAsync(CancellationToken ct = default);

    /// <summary>Records that this account closed or confirmed an announcement.</summary>
    Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default);
}
