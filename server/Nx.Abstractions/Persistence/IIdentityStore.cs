// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Composite persistence port for organization-isolated identity, device-session, RBAC, and audit records.
/// Consumers should prefer the narrower segregated interfaces when possible.
/// </summary>
public interface IIdentityStore
    : IOrganizationStore,
      IMemberDirectoryReader,
      IMemberCredentialStore,
      IDeviceSessionStore,
      IOrganizationRoleStore,
      IIdentityAuditReader
{
}
