// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Eyc;

namespace Nx.Infrastructure.Eyc;

/// <summary>
/// Fail-closed production <see cref="IEycRegistry"/> placeholder used until the live EYC endpoint is configured.
/// </summary>
public sealed class UnconfiguredEycRegistry : IEycRegistry
{
    /// <inheritdoc />
    public ValueTask<EycResult<EycOrganization>> CheckOrganizationAsync(EycOrganizationQuery query, CancellationToken ct = default)
        => Unavailable<EycOrganization>();

    /// <inheritdoc />
    public ValueTask<EycResult<EycAccount>> CheckAccountAsync(EycAccountQuery query, CancellationToken ct = default)
        => Unavailable<EycAccount>();

    /// <inheritdoc />
    public ValueTask<EycResult<EycActivation>> ActivateServerAsync(EycActivationRequest request, CancellationToken ct = default)
        => Unavailable<EycActivation>();

    /// <inheritdoc />
    public ValueTask<EycResult<EycActivation>> RenewActivationAsync(EycRenewRequest request, CancellationToken ct = default)
        => Unavailable<EycActivation>();

    /// <inheritdoc />
    public ValueTask<EycResult<EycServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default)
        => Unavailable<EycServerStatus>();

    private static ValueTask<EycResult<T>> Unavailable<T>()
        => ValueTask.FromResult(EycResult.Failure<T>(
            new EycError(EycErrorCode.Unavailable, true, Guid.NewGuid().ToString("N"))));
}
