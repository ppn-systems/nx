// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Socket.Identity;

/// <summary>
/// Immutable active member directory entry returned by <c>ListOrganizationMembers</c>.
/// </summary>
public sealed record OrganizationMemberSnapshot(
    Guid MemberId,
    string DisplayName,
    string Email,
    Guid AvatarObjectId = default);
