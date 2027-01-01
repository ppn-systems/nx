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
using Nx.Contracts.Identity.Settings.S2C;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;

namespace Nx.Handlers.Realtime.Notifiers;

internal sealed class OrganizationRealtimeNotifier : IOrganizationRealtimeNotifier
{
    private readonly IConnectionBroadcaster _broadcaster;
    private readonly IConnectionGroupRegistry _groups;
    private readonly RealtimeFailureLog _failures;

    public OrganizationRealtimeNotifier(IConnectionBroadcaster broadcaster, IConnectionGroupRegistry groups, RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(broadcaster);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(failures);
        _broadcaster = broadcaster;
        _groups = groups;
        _failures = failures;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Best-effort push; clients get the name and logo again at their next sign-in.")]
    public async Task PublishProfileChangedAsync(
        OrganizationId organizationId,
        OrganizationProfile profile,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        try
        {
            using PacketScope<OrganizationProfileChangedEvent> lease = PacketFactory<OrganizationProfileChangedEvent>.Acquire();
            lease.Value.Name = profile.Name;
            lease.Value.LogoObjectId = profile.LogoObjectId?.Value ?? Guid.Empty;

            await _broadcaster
                .MulticastAsync(_groups, RealtimeGroupNames.Organization(organizationId), lease.Value, true, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failures.Report(RealtimeOperation.OrganizationProfileChanged, organizationId, ex);
        }
    }
}
