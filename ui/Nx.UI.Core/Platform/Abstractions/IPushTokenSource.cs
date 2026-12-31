// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Push;

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>
/// Platform source of the push token for this device (FCM on Android, APNs device token on iOS).
/// Desktop heads use <see cref="NullPushTokenSource"/> until desktop push is added.
/// </summary>
public interface IPushTokenSource
{
    /// <summary>Delivery provider the token belongs to.</summary>
    PushDeviceProvider Provider { get; }

    /// <summary>Client platform of this device.</summary>
    PushDevicePlatform Platform { get; }

    /// <summary>Gets the current token, or <see langword="null"/> when none is available (unsupported, denied, or offline).</summary>
    ValueTask<string?> GetTokenAsync(CancellationToken ct = default);

    /// <summary>
    /// Stops delivery to the current token from this device alone, for a sign-out the server did not hear of. Every
    /// account on the device shares the token. A platform that cannot do it now remembers it and does it before it
    /// hands out a token again. It holds no credential and no account data.
    /// </summary>
    Task DiscardTokenAsync(CancellationToken ct = default);

    /// <summary>Raised when the platform rotates the token. The argument is the new token.</summary>
    event EventHandler<string>? TokenChanged;
}

/// <summary>No-op <see cref="IPushTokenSource"/> that never yields a token.</summary>
public sealed class NullPushTokenSource : IPushTokenSource
{
    /// <inheritdoc />
    public PushDeviceProvider Provider => PushDeviceProvider.Fcm;

    /// <inheritdoc />
    public PushDevicePlatform Platform => PushDevicePlatform.Windows;

    /// <inheritdoc />
    public event EventHandler<string>? TokenChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public ValueTask<string?> GetTokenAsync(CancellationToken ct = default) => ValueTask.FromResult<string?>(null);

    /// <inheritdoc />
    public Task DiscardTokenAsync(CancellationToken ct = default) => Task.CompletedTask;
}
