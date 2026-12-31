// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Handlers.Realtime.Notifiers;

/// <summary>
/// Used when no resolver is composed; the audience cannot be known, so only managers receive the push.
/// </summary>
internal sealed class ManagersOnlyAudienceResolver : IAudienceResolver
{
    private readonly RealtimeFailureLog _failures;

    public ManagersOnlyAudienceResolver(RealtimeFailureLog failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        _failures = failures;
    }

    public Task<Audience> ResolveAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        _failures.ReportResolverMissing(organizationId);
        return Task.FromResult(new Audience(VisibilityMode.AssignedOnly, []));
    }
}
