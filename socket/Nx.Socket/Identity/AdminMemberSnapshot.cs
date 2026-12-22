// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Members;

namespace Nx.Socket.Identity;

/// <summary>
/// Immutable administrative member row returned by <c>ListMembersForAdmin</c>.
/// </summary>
public sealed record AdminMemberSnapshot(
    Guid MemberId,
    string DisplayName,
    string Email,
    MemberStatus Status,
    bool MustChangePassword,
    IReadOnlyList<string> RoleSlugs,
    long LastSeenAtUnixMs,
    long CreatedAtUnixMs,
    int ActiveSessionCount);
