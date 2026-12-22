// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// One member's recomputed summary role and capabilities, written together with a <c>permission_epoch</c> bump.
/// </summary>
/// <param name="MemberId">Member whose summary columns are updated.</param>
/// <param name="SummaryRole">Summary <see cref="OrganizationRole"/> derived from the effective permission set.</param>
/// <param name="SummaryCapabilities">Summary <see cref="OrganizationCapabilities"/> derived from the effective permission set.</param>
public readonly record struct MemberRoleSummaryUpdate(
    MemberId MemberId,
    OrganizationRole SummaryRole,
    OrganizationCapabilities SummaryCapabilities);
