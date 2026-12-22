// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Runtime.Outbound;

/// <summary>Raised only when the provider call's own deadline fired while the outer token is live.</summary>
public sealed class ProviderCallTimedOutException : Exception
{
}

/// <summary>Bounds a provider call with a deadline; never hand the deadline token to a database call.</summary>
public static class ProviderCall
{
    /// <summary>Runs <paramref name="call"/> under <paramref name="timeout"/>; shutdown keeps its own path.</summary>
    public static async Task<T> RunAsync<T>(TimeSpan timeout, TimeProvider time, Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(call);
        using CancellationTokenSource deadline = new(timeout, time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await call(linked.Token).ConfigureAwait(false);
        }
        catch (Exception) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new ProviderCallTimedOutException();
        }
    }
}
