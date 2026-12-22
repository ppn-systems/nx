// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Socket.Sessions;

/// <summary>
/// Thrown by a transport when the server answered by refusing a request before it was handled. During a sign-in it
/// counts as a reply with <see cref="Status"/>; during a resume it is a failed attempt that keeps the stored token.
/// </summary>
public sealed class SessionRefusedException : Exception
{
    /// <summary>Initializes a new <see cref="SessionRefusedException"/>.</summary>
    public SessionRefusedException()
    {
    }

    /// <summary>Initializes a new <see cref="SessionRefusedException"/>.</summary>
    public SessionRefusedException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new <see cref="SessionRefusedException"/>.</summary>
    public SessionRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new <see cref="SessionRefusedException"/> for a refusal that maps to <paramref name="status"/>.</summary>
    public SessionRefusedException(OpStatus status, Exception innerException)
        : base("The server refused the request.", innerException)
        => this.Status = status;

    /// <summary>Gets the status a reply would have carried.</summary>
    public OpStatus Status { get; } = OpStatus.Fault;
}
