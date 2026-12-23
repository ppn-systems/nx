// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Announcements;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Identity;

/// <summary>What an administrator wrote, as it came from the client.</summary>
public readonly record struct AnnouncementInput(string Title, string Body, AnnouncementLevel Level, long StartsAtUnixMs, long EndsAtUnixMs);

/// <summary>One page of announcements for their administrator.</summary>
public sealed record ManagedAnnouncementPage(IReadOnlyList<ManagedAnnouncement> Announcements, bool HasMore, DateTimeOffset ReadAt);

/// <summary>Announcements to everybody in the organization.</summary>
public interface IAnnouncementService
{
    /// <summary>The active announcements as the calling member sees them.</summary>
    Task<(OpStatus Status, IReadOnlyList<MemberAnnouncement> Announcements)> ListMineAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Closes or confirms an active announcement for the calling member.</summary>
    Task<OpStatus> DismissAsync(RequestContext context, Guid announcementId, CancellationToken ct = default);

    /// <summary>One page of every announcement; needs <c>organization.announcement.manage</c>.</summary>
    Task<(OpStatus Status, ManagedAnnouncementPage? Page)> ListAsync(RequestContext context, long beforeEndsAtUnixMs, Guid beforeId, CancellationToken ct = default);

    /// <summary>Creates an announcement.</summary>
    Task<OpStatus> CreateAsync(RequestContext context, AnnouncementInput input, CancellationToken ct = default);

    /// <summary>Corrects a planned announcement; <c>Stale</c> when it started or was changed since the caller read it.</summary>
    Task<OpStatus> UpdateAsync(RequestContext context, Guid announcementId, AnnouncementInput input, long seenUpdatedAtUnixMs, CancellationToken ct = default);

    /// <summary>Ends an active announcement now.</summary>
    Task<OpStatus> EndAsync(RequestContext context, Guid announcementId, CancellationToken ct = default);

    /// <summary>Withdraws a planned or active announcement.</summary>
    Task<OpStatus> WithdrawAsync(RequestContext context, Guid announcementId, CancellationToken ct = default);

    /// <summary>Handles the starts and ends the organization reached since the last call, and tells its members.</summary>
    Task ProcessDueAsync(OrganizationId organizationId, CancellationToken ct = default);
}
