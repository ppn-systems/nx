// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>Organization-isolated persistence of announcements and of who closed them. Every write is audited where it changes an announcement.</summary>
public interface IAnnouncementStore
{
    /// <summary>The announcements active at <paramref name="now"/>, important ones first, then the latest start.</summary>
    Task<IReadOnlyList<MemberAnnouncement>> ListActiveAsync(OrganizationId organizationId, MemberId memberId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>One page of every announcement, latest end first, after the row (<paramref name="beforeEndsAt"/>, <paramref name="beforeId"/>).</summary>
    Task<IReadOnlyList<ManagedAnnouncement>> ListAsync(OrganizationId organizationId, DateTimeOffset? beforeEndsAt, Guid beforeId, int limit, CancellationToken ct = default);

    /// <summary>Stores a new announcement; <see cref="OpStatus.Conflict"/> when the active limit would be passed.</summary>
    Task<OpStatus> CreateAsync(OrganizationId organizationId, MemberId actorId, AnnouncementDraft draft, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Replaces a planned announcement; <see cref="OpStatus.Stale"/> once it started or was withdrawn.</summary>
    Task<OpStatus> UpdatePlannedAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, AnnouncementDraft draft, DateTimeOffset seenUpdatedAt, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Ends an active announcement at <paramref name="now"/>; <see cref="OpStatus.Stale"/> when it is not active.</summary>
    Task<OpStatus> EndAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Withdraws a planned or active announcement; <see cref="OpStatus.Stale"/> when it already ended or was withdrawn.</summary>
    Task<OpStatus> WithdrawAsync(OrganizationId organizationId, MemberId actorId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Records that the member closed or confirmed an active announcement; repeating it changes nothing.</summary>
    Task<(OpStatus Status, bool Recorded)> DismissAsync(OrganizationId organizationId, MemberId memberId, Guid announcementId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Handles every start and end reached by <paramref name="now"/> that was not handled yet, once across restarts and
    /// processes. A start of an important announcement queues one push row for each active member who has a push device.
    /// Returns whether anything started or ended, so that connected members should read the list again.
    /// </summary>
    Task<bool> ProcessDueAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct = default);
}
