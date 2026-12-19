// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Session;

namespace Nx.Shell.Services;

/// <summary>Shared fault guard for typed socket calls made by the session collaborators.</summary>
internal static class SocketCallGuard
{
    /// <summary>Runs a socket call; cancellation propagates, any other failure becomes <see cref="OpStatus.Fault"/>.</summary>
    internal static async Task<OpStatus> StatusAsync(Func<Task<OpStatus>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.TryMap(ex, out OpStatus mapped))
        {
            return mapped;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return OpStatus.Fault;
        }
    }

    /// <summary>Runs a socket call returning a typed outcome; failures map to <paramref name="fault"/>.</summary>
    internal static async Task<T> OutcomeAsync<T>(Func<Task<T>> call, T fault)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return fault;
        }
    }
}
