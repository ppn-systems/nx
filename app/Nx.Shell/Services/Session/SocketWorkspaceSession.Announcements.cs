// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Socket.Identity.Organizations;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession : IAnnouncementWorkspaceSession
{
    /// <inheritdoc />
    public event Action? AnnouncementsChanged;

    /// <inheritdoc />
    public Task<(OpStatus Status, IReadOnlyList<AnnouncementItem> Announcements)> ListAnnouncementsAsync(CancellationToken ct = default)
        => SocketCallGuard.AnsweredAsync(
            async () =>
            {
                (OpStatus status, IReadOnlyList<AnnouncementSnapshot> rows) =
                    await _socket.Announcements.ListMyAnnouncementsAsync(ct).ConfigureAwait(false);
                List<AnnouncementItem> items = new(rows.Count);
                foreach (AnnouncementSnapshot row in rows)
                {
                    items.Add(new AnnouncementItem(
                        row.AnnouncementId,
                        row.Title,
                        row.Body,
                        row.Level == AnnouncementLevel.Important,
                        row.StartsAt,
                        row.EndsAt,
                        row.Dismissed));
                }

                return (status, (IReadOnlyList<AnnouncementItem>)items);
            },
            static status => (status, (IReadOnlyList<AnnouncementItem>)[]),
            ct);

    /// <inheritdoc />
    public Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default)
        => SocketCallGuard.AnsweredAsync(
            () => _socket.Announcements.DismissAnnouncementAsync(announcementId, ct),
            static status => status,
            ct);

    private void OnAnnouncementsPush() => this.AnnouncementsChanged?.Invoke();
}
