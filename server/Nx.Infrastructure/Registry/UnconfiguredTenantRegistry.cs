// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Registry;

namespace Nx.Infrastructure.Registry;

/// <summary>
/// Fail-closed production <see cref="ITenantRegistry"/> placeholder used until the live tenant registry endpoint is configured.
/// </summary>
public sealed class UnconfiguredTenantRegistry : ITenantRegistry
{
    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryOrganization>> CheckOrganizationAsync(RegistryOrganizationQuery query, CancellationToken ct = default)
        => Unavailable<RegistryOrganization>();

    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryAccount>> CheckAccountAsync(RegistryAccountQuery query, CancellationToken ct = default)
        => Unavailable<RegistryAccount>();

    /// <inheritdoc />
    public ValueTask<RegistryResult<ServerActivation>> ActivateServerAsync(ServerActivationRequest request, CancellationToken ct = default)
        => Unavailable<ServerActivation>();

    /// <inheritdoc />
    public ValueTask<RegistryResult<ServerActivation>> RenewActivationAsync(ServerActivationRenewRequest request, CancellationToken ct = default)
        => Unavailable<ServerActivation>();

    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default)
        => Unavailable<RegistryServerStatus>();

    private static ValueTask<RegistryResult<T>> Unavailable<T>()
        => ValueTask.FromResult(RegistryResult.Failure<T>(
            new RegistryError(RegistryErrorCode.Unavailable, true, Guid.NewGuid().ToString("N"))));
}
