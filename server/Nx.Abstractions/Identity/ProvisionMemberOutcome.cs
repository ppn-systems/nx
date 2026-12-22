// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Result of pre-provisioning a member inside an organization.
/// </summary>
public sealed record ProvisionMemberOutcome(
    OpStatus Status,
    MemberId MemberId);
