// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Identity;

/// <summary>
/// Result of resolving an opaque session token hash in the global token lookup table.
/// </summary>
/// <param name="OrganizationId">Owning organization identifier.</param>
/// <param name="SessionId">Device session identifier.</param>
public readonly record struct DeviceSessionTokenMatch(OrganizationId OrganizationId, DeviceSessionId SessionId);
