// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Socket.Connection;
using Nx.Socket.Identity;

namespace Nx.Web.ViewModels.Session;

/// <summary>Classifies transport results for the session layer and reads the privacy-notice status.</summary>
internal static class SessionTransport
{
    /// <summary>Returns whether <paramref name="status"/> means the server is busy or unreachable, not that it rejected the caller.</summary>
    internal static bool IsTransient(OpStatus status)
        => status is OpStatus.RateLimited or OpStatus.Unavailable or OpStatus.Fault;

    /// <summary>Returns whether <paramref name="ex"/> is a transport failure the session handles (never memory pressure or cancellation).</summary>
    internal static bool IsTransportFailure(Exception ex)
        => ex is not (OutOfMemoryException or OperationCanceledException);

    /// <summary>
    /// Reads the privacy-notice status. The notice is <see langword="null"/> when the call failed; the refusal is then the
    /// status of the server's rejection, or <see cref="OpStatus.Ok"/> when the server did not answer.
    /// </summary>
    internal static async Task<(PrivacyNoticeStatusSnapshot? Notice, OpStatus Refusal)> ReadNoticeAsync(IComplianceSocketClient compliance, CancellationToken ct)
    {
        try
        {
            return (await compliance.GetPrivacyNoticeStatusAsync(ct).ConfigureAwait(false), OpStatus.Ok);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            return (null, RequestRejectionMapper.TryMap(ex, out OpStatus refusal) ? refusal : OpStatus.Ok);
        }
    }
}
