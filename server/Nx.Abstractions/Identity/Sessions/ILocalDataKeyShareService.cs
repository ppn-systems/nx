// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Identity.Sessions;

/// <summary>Gives the caller, and nobody else, the server's share of the key of the data on their devices.</summary>
public interface ILocalDataKeyShareService
{
    /// <summary>
    /// Returns the caller's value, or <see cref="OpStatus.Forbidden"/> with an empty array when the caller may not have it now.
    /// The returned array belongs to the caller of this method, which zeroes it after use.
    /// </summary>
    Task<(OpStatus Status, byte[] KeyShare)> GetOrCreateAsync(RequestContext context, CancellationToken ct = default);
}
