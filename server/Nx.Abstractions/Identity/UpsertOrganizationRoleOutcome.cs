// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Result of upserting an organization RBAC role.
/// </summary>
public sealed record UpsertOrganizationRoleOutcome(
    OpStatus Status,
    RoleId RoleId);
