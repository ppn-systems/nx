// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Identity;

/// <summary>
/// One page of <c>SearchOrganizationMembers</c>. When <see cref="HasMore"/> is true the two <c>Next</c> values ask for
/// the following page.
/// </summary>
public sealed record MemberSearchSnapshot(
    OpStatus Status,
    IReadOnlyList<OrganizationMemberSnapshot> Members,
    bool HasMore,
    string NextSortName,
    Guid NextMemberId);
