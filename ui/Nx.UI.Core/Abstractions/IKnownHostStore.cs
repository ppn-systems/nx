// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Store for SSH-style TOFU-pinned X25519 server public keys keyed by <c>host:port</c>.
/// </summary>
public interface IKnownHostStore
{
    /// <summary>
    /// Looks up a previously pinned host record by canonical <paramref name="hostKey"/>. <see langword="null"/> means that no
    /// pin exists; a list that cannot be read throws <see cref="System.IO.IOException"/> or
    /// <see cref="System.UnauthorizedAccessException"/>, and so do the two writes, which then change nothing.
    /// </summary>
    Task<KnownHostRecord?> GetAsync(string hostKey, CancellationToken ct = default);

    /// <summary>Saves or updates a user-confirmed host key pin.</summary>
    Task SaveAsync(KnownHostRecord record, CancellationToken ct = default);

    /// <summary>Removes a pinned host key record.</summary>
    Task RemoveAsync(string hostKey, CancellationToken ct = default);
}
