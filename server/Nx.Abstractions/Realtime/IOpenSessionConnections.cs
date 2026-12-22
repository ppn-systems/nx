// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Realtime;

/// <summary>A device session that at least one connection of this host is signed in with.</summary>
/// <param name="OrganizationId">The organization of the session.</param>
/// <param name="MemberId">The member of the session.</param>
/// <param name="SessionId">The device session.</param>
public readonly record struct OpenSession(OrganizationId OrganizationId, MemberId MemberId, DeviceSessionId SessionId);

/// <summary>The signed-in connections this host holds, seen by their device session.</summary>
public interface IOpenSessionConnections
{
    /// <summary>Lists each open session once, however many connections it has.</summary>
    IReadOnlyCollection<OpenSession> ListOpenSessions();

    /// <summary>
    /// Ends the connections that are still signed in with <paramref name="session"/>. A connection that has signed in with
    /// another session since it was listed is left alone.
    /// </summary>
    Task CloseSessionAsync(OpenSession session, CancellationToken ct = default);
}
