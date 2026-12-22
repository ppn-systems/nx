// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Persistence.Identity;
using Nx.Application.Chat;
using Nx.Application.Storage;
using Nx.Server.TestDoubles;

namespace Nx.Application.Tests;

/// <summary>Empty collaborators for the service dependencies a test does not observe.</summary>
internal static class TestDependencies
{
    internal static MediaAccess MediaAccess()
    {
        InMemoryOmnichannelStore store = new();
        return new MediaAccess(store, new InMemoryRoutingStore(store, TimeProvider.System));
    }

    /// <summary>A receipts cache over <paramref name="organizations"/>; without one no organization exists, so receipts stay off.</summary>
    internal static ChatReceiptsSettingCache ReceiptsCache(TimeProvider time, IOrganizationStore? organizations = null)
        => new(organizations ?? new InMemoryIdentityStore(), time, ChatReceiptsSettingCache.DefaultTimeToLive);
}
