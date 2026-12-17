// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;

namespace Nx.Socket.Identity;

/// <summary>
/// Client-side result of <see cref="Session.NxSocketSession.CompleteOidcSignInAsync"/>.
/// </summary>
public readonly record struct CompleteSignInOutcome(
    OpStatus Status,
    IdentityAuthFailure Failure,
    string SessionToken,
    Guid OrganizationId,
    Guid MemberId,
    Guid DeviceSessionId,
    string DisplayName,
    OrganizationRoleWire Role,
    OrganizationCapabilitiesWire Capabilities,
    [property: SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Wire reply carries home node WebSocket URL string.")]
    string HomeNodeWebSocketUrl)
{
    /// <summary>Gets a value indicating whether OIDC sign-in succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
