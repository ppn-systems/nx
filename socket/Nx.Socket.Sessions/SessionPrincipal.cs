// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Socket.Sessions;

/// <summary>The authenticated member of a live session.</summary>
public sealed record SessionPrincipal(
    Guid OrganizationId,
    Guid MemberId,
    Guid DeviceSessionId,
    string DisplayName,
    IReadOnlyList<string> RoleSlugs,
    IReadOnlyList<string> EffectivePermissions,
    bool IsOrganizationAdmin = false);
