// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Codec.Pooling;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Realtime;
using Nx.Contracts.Identity.Announcements.S2C;
using Nx.Domain.Identifiers;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class AnnouncementRealtimeNotifier : IAnnouncementRealtimeNotifier
{
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly RealtimeFailureLog _failures;

    public AnnouncementRealtimeNotifier(IConnectionBroadcaster broadcaster, IConnectionGroupRegistry groups, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(failures);
        _broadcaster = broadcaster;
        _groups = groups;
        _failures = failures;
    }

    public Task PublishAnnouncementsChangedAsync(OrganizationId organizationId, CancellationToken ct = default)
        => this.PublishAsync(organizationId, RealtimeGroupNames.Organization(organizationId), ct);

    public Task PublishAnnouncementsChangedToMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        => this.PublishAsync(organizationId, RealtimeGroupNames.Member(organizationId, memberId), ct);

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push; clients read the announcements again at their next connection.")]
    private async Task PublishAsync(OrganizationId organizationId, string group, CancellationToken ct)
    {
        try
        {
            using PacketScope<AnnouncementsChangedEvent> lease = PacketFactory<AnnouncementsChangedEvent>.Acquire();
            await _broadcaster
                .MulticastAsync(_groups, group, lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.AnnouncementsChanged, organizationId, ex);
        }
    }
}
