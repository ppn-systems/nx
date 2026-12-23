// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Socket.Identity;

/// <summary>
/// Immutable active member directory entry returned by <c>SearchOrganizationMembers</c>.
/// </summary>
public sealed record OrganizationMemberSnapshot(
    Guid MemberId,
    string DisplayName,
    string Email,
    Guid AvatarObjectId = default);
