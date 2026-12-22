// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.FCM.Providers;

/// <summary>Cached OAuth2 bearer token source.</summary>
internal interface IAccessTokenSource
{
    /// <summary>Returns a valid access token, refreshing it (single-flight) when needed.</summary>
    ValueTask<string> GetTokenAsync(CancellationToken ct);

    /// <summary>Drops the cached token after the provider rejected it.</summary>
    void Invalidate();
}
