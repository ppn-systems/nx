// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Showcase;

public sealed partial class ShowcaseWorkspaceSession
{
    private List<AnnouncementItem> _announcements = [];

    /// <inheritdoc />
    public event Action? AnnouncementsChanged;

    /// <summary>Replaces the organization's running announcements, as its administrator would.</summary>
    public void SetAnnouncements(params AnnouncementItem[] announcements)
    {
        _announcements = [.. announcements];
        this.AnnouncementsChanged?.Invoke();
    }

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<AnnouncementItem> Announcements)> ListAnnouncementsAsync(CancellationToken ct = default)
        => Task.FromResult((OpStatus.Ok, (IReadOnlyList<AnnouncementItem>)[.. _announcements]));

    /// <inheritdoc />
    public Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
    {
        if (_announcements.All(a => a.AnnouncementId != announcementId))
        {
            return Task.FromResult(OpStatus.NotFound);
        }

        _announcements = [.. _announcements.Select(a => a.AnnouncementId == announcementId ? a with { Dismissed = true } : a)];
        return Task.FromResult(OpStatus.Ok);
    }
}
