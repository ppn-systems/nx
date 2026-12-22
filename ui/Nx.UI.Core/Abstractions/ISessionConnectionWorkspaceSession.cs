// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Optional capability of an <see cref="IWorkspaceSession"/> whose connection can drop, be restored, or be ended by the server.
/// Probed with <c>is</c>; sessions without it behave as always connected.
/// </summary>
public interface ISessionConnectionWorkspaceSession
{
    /// <summary>Gets the current connection state.</summary>
    WorkspaceConnectionState ConnectionState { get; }

    /// <summary>Raised on a background thread when <see cref="ConnectionState"/> changes.</summary>
    event Action<WorkspaceConnectionState>? ConnectionStateChanged;

    /// <summary>Raised on a background thread when the server ended the session; carries no reason.</summary>
    event Action? SessionEnded;

    /// <summary>Tells the server to end this device session, then deletes only the stored token; never deletes local data.</summary>
    Task SignOutAsync(CancellationToken ct = default);
}
