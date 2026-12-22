// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;

namespace Nx.Socket.Identity;

/// <summary>
/// Client-side outcome of signing in with organization slug, email, and password.
/// </summary>
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Wire DTO projection carries home node WebSocket URL string.")]
public sealed record SignInWithPasswordOutcome(
    OpStatus Status,
    IdentityAuthFailure Failure,
    string SessionToken,
    Guid OrganizationId,
    Guid MemberId,
    Guid DeviceSessionId,
    string DisplayName,
    string[] RoleSlugs,
    string[] EffectivePermissions,
    bool MustChangePassword,
    string HomeNodeWebSocketUrl,
    bool IsOrganizationAdmin = false);
