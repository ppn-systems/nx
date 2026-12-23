// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Realtime;

/// <summary>Realtime port telling the members of an organization that their announcements changed.</summary>
public interface IAnnouncementRealtimeNotifier
{
    /// <summary>Asks every signed-in connection of the organization to read its announcements again; carries no content.</summary>
    Task PublishAnnouncementsChangedAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>Asks one member's own connections to read their announcements again; carries no content.</summary>
    Task PublishAnnouncementsChangedToMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default);
}
