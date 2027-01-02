// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;

namespace Nx.Abstractions.Push;

/// <summary>
/// Registers and unregisters push devices for the authenticated caller's own device session.
/// </summary>
public interface IPushDeviceService
{
    /// <summary>Registers (or refreshes) a push token owned by the caller.</summary>
    Task<RegisterPushDeviceOutcome> RegisterAsync(RequestContext context, RegisterPushDeviceCommand command, CancellationToken ct = default);

    /// <summary>Invalidates a push device owned by the caller; unknown or foreign ids are a no-op success.</summary>
    Task<OpStatus> UnregisterAsync(RequestContext context, Guid deviceId, CancellationToken ct = default);
}

/// <summary>Input for <see cref="IPushDeviceService.RegisterAsync"/>.</summary>
public sealed record RegisterPushDeviceCommand
{
    /// <summary>Delivery provider.</summary>
    public required PushProvider Provider { get; init; }

    /// <summary>Client platform.</summary>
    public required PushPlatform Platform { get; init; }

    /// <summary>Provider token or WNS channel URI. Never logged.</summary>
    public required string Token { get; init; }

    /// <summary>Client application identifier.</summary>
    public string AppId { get; init; } = string.Empty;

    /// <summary>Requested locale; anything other than <c>vi-VN</c>/<c>en-US</c> becomes <c>vi-VN</c>.</summary>
    public string Locale { get; init; } = "vi-VN";
}

/// <summary>Result of <see cref="IPushDeviceService.RegisterAsync"/>.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="DeviceId">Registered device id (empty on failure).</param>
public readonly record struct RegisterPushDeviceOutcome(OpStatus Status, Guid DeviceId);
