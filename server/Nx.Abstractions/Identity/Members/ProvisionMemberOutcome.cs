// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity.Members;

/// <summary>
/// Result of pre-provisioning a member inside an organization.
/// </summary>
/// <param name="Status">Outcome.</param>
/// <param name="MemberId">The created member.</param>
/// <param name="MinPasswordLength">The length the organization asks for, when the password was too short; else <c>0</c>.</param>
public sealed record ProvisionMemberOutcome(
    OpStatus Status,
    MemberId MemberId,
    int MinPasswordLength = 0);
