// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;

namespace Nx.Socket.Identity;

/// <summary>
/// Client-side result of <see cref="Abstractions.IDeviceSessionSocketClient.AuthenticateSessionAsync"/>.
/// </summary>
public readonly record struct SessionAuthOutcome(
    OpStatus Status,
    IdentityAuthFailure Failure,
    string RotatedSessionToken,
    Guid OrganizationId,
    Guid MemberId,
    Guid DeviceSessionId,
    string DisplayName,
    string[]? RoleSlugs = null,
    string[]? EffectivePermissions = null,
    bool IsOrganizationAdmin = false)
{
    /// <summary>Gets a value indicating whether session authentication succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;

    /// <summary>Gets the organization's name; empty when not known.</summary>
    public string OrganizationName { get; init; } = string.Empty;

    /// <summary>Gets the storage object of the organization's logo; empty when it has none.</summary>
    public Guid OrganizationLogoObjectId { get; init; }

    /// <summary>Gets whether the member must change the password before anything else.</summary>
    public bool MustChangePassword { get; init; }
}
