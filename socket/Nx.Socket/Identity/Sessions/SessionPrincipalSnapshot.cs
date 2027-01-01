// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Identity.Sessions;

/// <summary>Who a sign-in or a session authentication says the caller is.</summary>
internal sealed record SessionPrincipalSnapshot(
    Guid OrganizationId,
    Guid MemberId,
    Guid DeviceSessionId,
    string DisplayName,
    string[] EffectivePermissions,
    bool IsOrganizationAdmin,
    string OrganizationName,
    Guid OrganizationLogoObjectId);
