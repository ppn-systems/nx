// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Result of pre-provisioning a member inside an organization.
/// </summary>
public sealed record ProvisionMemberOutcome(
    RbacOperationStatus Status,
    MemberId MemberId,
    string InviteToken);
