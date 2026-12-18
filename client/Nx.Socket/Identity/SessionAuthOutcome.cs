// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;

namespace Nx.Socket.Identity;

/// <summary>
/// Client-side result of <see cref="Session.SocketSession.AuthenticateSessionAsync"/>.
/// </summary>
public readonly record struct SessionAuthOutcome(
    OpStatus Status,
    IdentityAuthFailure Failure,
    string RotatedSessionToken,
    Guid OrganizationId,
    Guid MemberId,
    Guid DeviceSessionId,
    string DisplayName,
    OrganizationRole Role,
    OrganizationCapabilities Capabilities,
    string[]? RoleSlugs = null,
    string[]? EffectivePermissions = null)
{
    /// <summary>Gets a value indicating whether session authentication succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
