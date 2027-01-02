// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Socket.Connection;

/// <summary>
/// For a typed request whose answer carries a status: the server refuses with a FAIL directive, which the caller gets as
/// that status instead of an exception.
/// </summary>
internal static class RequestRefusal
{
    /// <summary>
    /// Runs <paramref name="request"/>; a refusal (<see cref="OpStatus.Unauthorized"/>, <see cref="OpStatus.Forbidden"/>
    /// or <see cref="OpStatus.RateLimited"/>) becomes the answer of <paramref name="refused"/>. Any other failure propagates.
    /// </summary>
    public static async Task<T> AsAnswerAsync<T>(Func<Task<T>> request, Func<OpStatus, T> refused)
    {
        try
        {
            return await request().ConfigureAwait(false);
        }
        catch (Exception ex) when (RequestRejectionMapper.ToStatus(ex) is OpStatus.Unauthorized or OpStatus.Forbidden or OpStatus.RateLimited)
        {
            return refused(RequestRejectionMapper.ToStatus(ex));
        }
    }
}
