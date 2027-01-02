// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Abstractions.Context;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Application.Omnichannel.Deals;

/// <summary>What a caller may do with pipelines, as the stores of deals ask for it.</summary>
internal static class DealActors
{
    /// <summary>The caller of <paramref name="context"/>.</summary>
    public static DealActor From(RequestContext context) => new(
        context.MemberId.Value,
        context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign),
        context.Permissions.HasPermission(Permissions.OmnichannelPipelineOwn)
            && context.Permissions.HasPermission(Permissions.OmnichannelConversationHandle));
}
