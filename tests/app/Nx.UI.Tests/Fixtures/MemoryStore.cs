// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Storage.LocalStore;

namespace Nx.UI.Tests.Fixtures;

/// <summary>The local store of a test that needs no disk: the app's own store, opened in memory.</summary>
internal static class MemoryStore
{
    public static DiskLocalWorkspaceStore Open(string scopeKey = "0000000000000000", TimeProvider? time = null)
        => DiskLocalWorkspaceStore.OpenInMemory(scopeKey, time);
}
