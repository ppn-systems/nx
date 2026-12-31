// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Inbound;

/// <summary>When a customer message alerts the phones of the assignees.</summary>
public static class CustomerPushPolicy
{
    /// <summary>A message older than this when it is stored (a history load) alerts nobody.</summary>
    public static readonly TimeSpan MaxMessageAge = TimeSpan.FromHours(1);

    /// <summary>After an alert about a conversation was sent, the next message within this time alerts that member no more.</summary>
    public static readonly TimeSpan CollapseWindow = TimeSpan.FromMinutes(1);
}
