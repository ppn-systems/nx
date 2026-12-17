// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Abstract contract to the external EYC licensing and server-activation registry.
/// </summary>
public interface IEycRegistry
{
    /// <summary>Checks whether an organization is registered and active.</summary>
    ValueTask<EycResult<EycOrganization>> CheckOrganizationAsync(EycOrganizationQuery query, CancellationToken ct = default);

    /// <summary>Checks whether an account is registered for an organization.</summary>
    ValueTask<EycResult<EycAccount>> CheckAccountAsync(EycAccountQuery query, CancellationToken ct = default);

    /// <summary>Activates an Nx server instance with a one-time activation code.</summary>
    ValueTask<EycResult<EycActivation>> ActivateServerAsync(EycActivationRequest request, CancellationToken ct = default);

    /// <summary>Renews an active server activation before expiration.</summary>
    ValueTask<EycResult<EycActivation>> RenewActivationAsync(EycRenewRequest request, CancellationToken ct = default);

    /// <summary>Queries the current activation status of a server.</summary>
    ValueTask<EycResult<EycServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default);
}
