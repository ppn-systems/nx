// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;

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
    /// Returns whether <paramref name="ex"/> means a request got no answer. The socket client cancels a pending request
    /// when the connection drops, so a cancellation <paramref name="ct"/> did not ask for is one too.
    /// </summary>
    internal static bool IsUnanswered(Exception ex, CancellationToken ct)
        => IsTransportFailure(ex) || (ex is OperationCanceledException && !ct.IsCancellationRequested);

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
        catch (Exception ex) when (IsUnanswered(ex, ct))
        {
            return (null, RequestRejectionMapper.TryMap(ex, out OpStatus refusal) ? refusal : OpStatus.Ok);
        }
    }
}
