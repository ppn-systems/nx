// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.Core.Storage.Abstractions;

/// <summary>
/// Optional capability of an <see cref="IWorkspaceSession"/> whose stored data opens only with a value the server gives a
/// member who is signed in. Probed with <c>is</c>; sessions without it are always open.
/// </summary>
public interface ILocalDataWorkspaceSession
{
    /// <summary>Whether the stored data is open. Nothing of the session is shown before.</summary>
    bool IsLocalDataOpen { get; }

    /// <summary>Whether the session is authenticated on a connection that is up now.</summary>
    bool HasAuthenticatedConnection { get; }

    /// <summary>
    /// Waits for the server, however long it takes, and opens the stored data with its value. <see langword="false"/> when
    /// the server refused for the member's own state; nothing stored is touched then.
    /// </summary>
    Task<bool> OpenLocalDataAsync(CancellationToken ct = default);
}
