// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Application.Storage;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;

namespace Nx.Application.Tests.Fixtures;

/// <summary>Empty collaborators for the service dependencies a test does not observe.</summary>
internal static class TestDependencies
{
    internal static MediaAccess MediaAccess()
    {
        InMemoryOmnichannelStore store = new();
        return new MediaAccess(store, new InMemoryRoutingStore(store, TimeProvider.System));
    }

    internal static StorageQuota Quota() => new(new InMemoryStorageUsageStore(), TimeProvider.System, ceilingBytes: null);
}
