// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Abstractions.Context;

/// <summary>
/// Authenticated server-side execution context extracted from the connection registry.
/// Domain and application services receive this instead of transport types.
/// </summary>
/// <param name="OrganizationId">Authenticated organization identifier.</param>
/// <param name="MemberId">Authenticated member identifier.</param>
/// <param name="DeviceSessionId">Authenticated device session identifier.</param>
/// <param name="DeviceId">Client device identifier.</param>
/// <param name="Role">Summary organization role.</param>
/// <param name="Capabilities">Summary organization capability flags.</param>
/// <param name="Permissions">Compiled O(1) RBAC permission snapshot.</param>
/// <param name="RevocationEpoch">Monotonic revocation epoch of the device session.</param>
/// <param name="ConnectionKey">Transport-agnostic connection identifier.</param>
/// <param name="CancellationToken">Request cancellation token.</param>
public readonly record struct RequestContext(
    OrganizationId OrganizationId,
    MemberId MemberId,
    DeviceSessionId DeviceSessionId,
    Guid DeviceId,
    OrganizationRole Role,
    OrganizationCapabilities Capabilities,
    EffectivePermissionSet Permissions,
    int RevocationEpoch,
    ulong ConnectionKey,
    CancellationToken CancellationToken);
