// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for self-service account credential management.
/// </summary>
public interface IAccountWorkspaceSession
{
    /// <summary>Changes the signed-in member's own password and optionally revokes other device sessions.</summary>
    Task<OpStatus> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default);
}
