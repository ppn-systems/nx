// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using Nx.Contracts.Common;

namespace Nx.Socket.Connection;

/// <summary>Maps a typed Nalix request rejection to an <see cref="OpStatus"/>.</summary>
public static class RequestRejectionMapper
{
    /// <summary>Returns <see langword="true"/> only when <paramref name="exception"/> is a <see cref="RequestRejectedException"/>.</summary>
    public static bool TryMap(Exception exception, out OpStatus status)
    {
        if (exception is not RequestRejectedException rejected)
        {
            status = OpStatus.Fault;
            return false;
        }

        ProtocolReason reason = rejected.Reason;
        if (reason == ProtocolReason.RATE_LIMITED)
        {
            status = OpStatus.RateLimited;
        }
        else if (reason is ProtocolReason.UNAUTHENTICATED or ProtocolReason.TOKEN_EXPIRED or ProtocolReason.TOKEN_REVOKED)
        {
            status = OpStatus.Unauthorized;
        }
        else if (reason is ProtocolReason.UNAUTHORIZED or ProtocolReason.FORBIDDEN)
        {
            status = OpStatus.Forbidden;
        }
        else if (reason is ProtocolReason.SERVICE_UNAVAILABLE or ProtocolReason.OVERLOADED or ProtocolReason.MAINTENANCE or ProtocolReason.TEMPORARY_FAILURE)
        {
            status = OpStatus.Unavailable;
        }
        else
        {
            status = OpStatus.Fault;
        }

        return true;
    }

    /// <summary>Maps any failure to its <see cref="OpStatus"/>: the rejection's status, otherwise <see cref="OpStatus.Fault"/>.</summary>
    public static OpStatus ToStatus(Exception exception)
        => TryMap(exception, out OpStatus status) ? status : OpStatus.Fault;
}
