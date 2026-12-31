// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for self-service account credential management.
/// </summary>
public interface IAccountWorkspaceSession
{
    /// <summary>
    /// Raised after the server-computed organization Admin/Owner flag of <c>Account</c> changed
    /// (permission push or re-authentication); the argument is the new flag.
    /// </summary>
    event Action<bool>? OrganizationAdminChanged;

    /// <summary>
    /// Whether the member still has a temporary password. While true the server answers the change of the password and the
    /// sign-out only, so the account is not opened.
    /// </summary>
    bool IsPasswordChangeRequired { get; }

    /// <summary>
    /// Raised once when <see cref="IsPasswordChangeRequired"/> turns false, after a change or a resume that no longer asks
    /// for one. It may be raised on any thread.
    /// </summary>
    event Action? PasswordChangeRequirementEnded;

    /// <summary>
    /// Changes the signed-in member's own password and optionally revokes other device sessions. A password refused as too
    /// short comes with the length the organization asks for.
    /// </summary>
    Task<(OpStatus Status, int MinPasswordLength)> ChangeOwnPasswordAsync(
        string currentPassword,
        string newPassword,
        bool revokeOtherSessions = false,
        CancellationToken ct = default);

    /// <summary>
    /// Lists where the signed-in member is signed in. Offline and refused are answers, not exceptions.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<DeviceSessionItem> Sessions)> ListOwnDeviceSessionsAsync(CancellationToken ct = default);

    /// <summary>Signs one of the member's own devices out. Offline and refused are answers, not exceptions.</summary>
    Task<OpStatus> RevokeOwnDeviceSessionAsync(Guid deviceSessionId, CancellationToken ct = default);
}
