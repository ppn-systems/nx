// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Handlers.Session;

internal sealed record AuthenticatedPrincipal(
    OrganizationId OrganizationId,
    MemberId MemberId,
    DeviceSessionId DeviceSessionId,
    Guid DeviceId,
    OrganizationRole Role,
    OrganizationCapabilities Capabilities,
    EffectivePermissionSet Permissions,
    int RevocationEpoch,
    bool MustChangePassword = false);
