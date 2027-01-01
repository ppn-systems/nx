// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;

namespace Nx.Socket.Identity.Sessions;

/// <summary>How a request for the local data key share ended.</summary>
public enum LocalDataKeyShareResult : byte
{
    /// <summary>The server gave the value.</summary>
    Received = 1,

    /// <summary>The server answered without the value; <see cref="LocalDataKeyShareOutcome.Status"/> says why.</summary>
    Refused = 2,

    /// <summary>No answer arrived.</summary>
    NoAnswer = 3,

    /// <summary>The reply said the request succeeded and did not hold a value of the right length, or held only zeros.</summary>
    MalformedReply = 4,
}

/// <summary>The outcome of a request for the local data key share.</summary>
public sealed class LocalDataKeyShareOutcome
{
    internal LocalDataKeyShareOutcome(LocalDataKeyShareResult result, OpStatus status, byte[] keyShare)
    {
        this.Result = result;
        this.Status = status;
        this.KeyShare = keyShare;
    }

    /// <summary>How the request ended.</summary>
    public LocalDataKeyShareResult Result { get; }

    /// <summary>The status the server answered with; <see cref="OpStatus.Fault"/> without an answer.</summary>
    public OpStatus Status { get; }

    /// <summary>The secret value when <see cref="Result"/> is <see cref="LocalDataKeyShareResult.Received"/>, otherwise empty. The caller zeroes it.</summary>
    public byte[] KeyShare { get; }
}
