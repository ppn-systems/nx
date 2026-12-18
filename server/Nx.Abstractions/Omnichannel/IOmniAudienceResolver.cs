// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Resolves who may see a conversation so realtime fan-out can filter per connection.</summary>
public interface IOmniAudienceResolver
{
    /// <summary>Resolves the visibility mode and assignees of a conversation; fails open to <see cref="OmniAudience.Everyone"/> only when the conversation no longer exists.</summary>
    Task<OmniAudience> ResolveAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default);
}
