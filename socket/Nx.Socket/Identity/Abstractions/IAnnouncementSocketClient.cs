// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Organizations;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>Announcements to everybody in the organization over the encrypted session.</summary>
public interface IAnnouncementSocketClient
{
    /// <summary>Reads the active announcements; empty on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, IReadOnlyList<AnnouncementSnapshot> Announcements)> ListMyAnnouncementsAsync(CancellationToken ct = default);

    /// <summary>Closes or confirms an active announcement.</summary>
    Task<OpStatus> DismissAnnouncementAsync(Guid announcementId, CancellationToken ct = default);

    /// <summary>
    /// Reads one page of every announcement, latest end first; pass the last row of the previous page to read on. Requires
    /// <c>organization.announcement.manage</c>.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<ManagedAnnouncementSnapshot> Announcements, bool HasMore)> ListAnnouncementsAsync(
        ManagedAnnouncementSnapshot? after = null,
        CancellationToken ct = default);

    /// <summary>Creates an announcement; <see cref="OpStatus.Conflict"/> when too many would be active at once.</summary>
    Task<OpStatus> CreateAnnouncementAsync(AnnouncementText text, CancellationToken ct = default);

    /// <summary>Corrects a planned announcement; <see cref="OpStatus.Stale"/> once it started.</summary>
    Task<OpStatus> UpdateAnnouncementAsync(Guid announcementId, AnnouncementText text, DateTimeOffset seenUpdatedAt, CancellationToken ct = default);

    /// <summary>Ends an active announcement now.</summary>
    Task<OpStatus> EndAnnouncementAsync(Guid announcementId, CancellationToken ct = default);

    /// <summary>Withdraws a planned or active announcement.</summary>
    Task<OpStatus> WithdrawAnnouncementAsync(Guid announcementId, CancellationToken ct = default);

    /// <summary>Subscribes to the push that says the announcements changed.</summary>
    IDisposable SubscribeAnnouncementsChanged(Action callback);
}
