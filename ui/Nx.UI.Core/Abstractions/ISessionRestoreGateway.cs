// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>Optional capability of an <see cref="IServerConnectionGateway"/> that can restore stored accounts.</summary>
public interface ISessionRestoreGateway
{
    /// <summary>The scope keys of the stored accounts, the most recently used first.</summary>
    Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns the session of the stored account <paramref name="scopeKey"/> without waiting for the network, or
    /// <see langword="null"/> when it cannot be restored or the account already has a session.
    /// </summary>
    Task<IWorkspaceSession?> RestoreAccountAsync(string scopeKey, CancellationToken ct = default);

    /// <summary>
    /// As <see cref="RestoreAccountAsync"/>, for the most recently used stored account of
    /// <paramref name="organizationId"/>.
    /// </summary>
    Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default);
}
