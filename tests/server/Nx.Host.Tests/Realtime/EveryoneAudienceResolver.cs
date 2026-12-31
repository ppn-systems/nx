// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Host.Tests.Realtime;

/// <summary>Resolver double for an organization whose visibility setting is <c>All</c>.</summary>
internal sealed class EveryoneAudienceResolver : IAudienceResolver
{
    public Task<Audience> ResolveAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
        => Task.FromResult(Audience.Everyone);
}
