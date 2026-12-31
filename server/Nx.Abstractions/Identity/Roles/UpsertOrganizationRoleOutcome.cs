// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity.Roles;

/// <summary>
/// Result of upserting an organization RBAC role.
/// </summary>
public sealed record UpsertOrganizationRoleOutcome(
    OpStatus Status,
    RoleId RoleId);
