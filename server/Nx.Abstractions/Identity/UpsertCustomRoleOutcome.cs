// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Result of upserting a custom RBAC role.
/// </summary>
public sealed record UpsertCustomRoleOutcome(
    OpStatus Status,
    RoleId RoleId);
