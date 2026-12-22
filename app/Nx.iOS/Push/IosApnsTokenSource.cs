// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using Nx.Contracts.Identity.Push;
using Nx.UI.Core.Abstractions;

namespace Nx.iOS.Push;

/// <summary>
/// iOS push token source that uses the native APNs device token directly (<c>provider = apns</c>, no Firebase SDK).
/// The app delegate feeds it from the <c>RegisteredForRemoteNotifications</c> callbacks. Tokens are never logged.
/// </summary>
public sealed class IosApnsTokenSource : IPushTokenSource
{
    private readonly TaskCompletionSource<string?> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _token;

    /// <summary>Process-wide instance fed by <see cref="AppDelegate"/>.</summary>
    public static IosApnsTokenSource Instance { get; } = new();

    /// <inheritdoc />
    public PushDeviceProvider Provider => PushDeviceProvider.Apns;

    /// <inheritdoc />
    public PushDevicePlatform Platform => PushDevicePlatform.Ios;

    /// <inheritdoc />
    public event EventHandler<string>? TokenChanged;

    /// <inheritdoc />
    public async ValueTask<string?> GetTokenAsync(CancellationToken ct = default)
    {
        string? current = Volatile.Read(ref _token);
        if (current is not null)
        {
            return current;
        }

        // Wait (bounded) for the system to hand us a token after RegisterForRemoteNotifications.
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            return await _first.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Converts the APNs <paramref name="deviceToken"/> to lowercase hex and publishes it.</summary>
    public void OnRegistered(NSData deviceToken)
    {
        ArgumentNullException.ThrowIfNull(deviceToken);

        string hex = Convert.ToHexStringLower([.. deviceToken]);
        string? previous = Interlocked.Exchange(ref _token, hex);

        _ = _first.TrySetResult(hex);
        if (!string.Equals(previous, hex, StringComparison.Ordinal))
        {
            this.TokenChanged?.Invoke(this, hex);
        }
    }

    /// <summary>Called when remote-notification registration failed or was denied: no token is available.</summary>
    public void OnRegistrationFailed() => _ = _first.TrySetResult(null);
}
