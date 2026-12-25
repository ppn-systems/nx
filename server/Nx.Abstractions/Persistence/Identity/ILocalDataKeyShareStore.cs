// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>The server's share of the key of the data on a member's devices: one value per member, never changed.</summary>
public interface ILocalDataKeyShareStore
{
    /// <summary>
    /// Returns a copy of the member's value, storing <paramref name="candidate"/> first when there is none. Returns
    /// <see langword="null"/>, and stores nothing, unless at <paramref name="nowUtc"/> the organization and the member are
    /// active, the member does not have to change the password, and the session is the member's and live.
    /// </summary>
    Task<byte[]?> GetOrCreateAsync(
        OrganizationId organizationId,
        MemberId memberId,
        DeviceSessionId sessionId,
        byte[] candidate,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
