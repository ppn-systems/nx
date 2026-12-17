// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.Abstractions.Registry;

/// <summary>
/// Abstract contract to the external tenant licensing and server-activation registry.
/// </summary>
public interface ITenantRegistry
{
    /// <summary>Checks whether an organization is registered and active.</summary>
    ValueTask<RegistryResult<RegistryOrganization>> CheckOrganizationAsync(RegistryOrganizationQuery query, CancellationToken ct = default);

    /// <summary>Checks whether an account is registered for an organization.</summary>
    ValueTask<RegistryResult<RegistryAccount>> CheckAccountAsync(RegistryAccountQuery query, CancellationToken ct = default);

    /// <summary>Activates an Nx server instance with a one-time activation code.</summary>
    ValueTask<RegistryResult<ServerActivation>> ActivateServerAsync(ServerActivationRequest request, CancellationToken ct = default);

    /// <summary>Renews an active server activation before expiration.</summary>
    ValueTask<RegistryResult<ServerActivation>> RenewActivationAsync(ServerActivationRenewRequest request, CancellationToken ct = default);

    /// <summary>Queries the current activation status of a server.</summary>
    ValueTask<RegistryResult<RegistryServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default);
}
