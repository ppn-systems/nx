// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>Optional capability of an <see cref="IServerConnectionGateway"/> that can restore the last signed-in account.</summary>
public interface ISessionRestoreGateway
{
    /// <summary>
    /// Returns the last-used account's session without waiting for the network, or <see langword="null"/> when there is none.
    /// </summary>
    Task<IWorkspaceSession?> RestoreLastSessionAsync(CancellationToken ct = default);

    /// <summary>
    /// As <see cref="RestoreLastSessionAsync"/>, for the most recently used stored account of
    /// <paramref name="organizationId"/>.
    /// </summary>
    Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default);
}
