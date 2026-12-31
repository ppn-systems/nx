// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using Nx.Contracts.Identity.Push;
using Nx.UI.Core.Platform.Abstractions;
using UIKit;
using UserNotifications;

namespace Nx.iOS.Push;

/// <summary>
/// iOS push token source that uses the native APNs device token directly (<c>provider = apns</c>, no Firebase SDK).
/// The app delegate feeds it from the <c>RegisteredForRemoteNotifications</c> callbacks. Tokens are never logged.
/// Only a signed-in account asks for a token, and only then is the member asked to allow notifications.
/// A discard unregisters from APNs, which needs no network, until a signed-in account asks for a token again.
/// </summary>
public sealed class IosApnsTokenSource : IPushTokenSource
{
    private const string DiscardedKey = "nx_push_discarded";

    private TaskCompletionSource<string?> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _token;

    /// <summary>Process-wide instance fed by <see cref="AppDelegate"/>.</summary>
    public static IosApnsTokenSource Instance { get; } = new();

    /// <summary>Whether the last thing asked for was a discard: nothing is then registered.</summary>
    public static bool IsDiscarded => NSUserDefaults.StandardUserDefaults.BoolForKey(DiscardedKey);

    /// <inheritdoc />
    public PushDeviceProvider Provider => PushDeviceProvider.Apns;

    /// <inheritdoc />
    public PushDevicePlatform Platform => PushDevicePlatform.Ios;

    /// <inheritdoc />
    public event EventHandler<string>? TokenChanged;

    /// <inheritdoc />
    public async ValueTask<string?> GetTokenAsync(CancellationToken ct = default)
    {
        if (IsDiscarded)
        {
            NSUserDefaults.StandardUserDefaults.SetBool(false, DiscardedKey);
        }

        string? current = Volatile.Read(ref _token);
        if (current is not null)
        {
            return current;
        }

        this.AuthorizeAndRegister(ct);

        // Wait (bounded) for the system to hand us a token after RegisterForRemoteNotifications.
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            return await Volatile.Read(ref _first).Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public Task DiscardTokenAsync(CancellationToken ct = default)
    {
        NSUserDefaults.StandardUserDefaults.SetBool(true, DiscardedKey);
        _ = Interlocked.Exchange(ref _token, null);
        _ = Interlocked.Exchange(ref _first, new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously));
        NSRunLoop.Main.BeginInvokeOnMainThread(static () => UIApplication.SharedApplication.UnregisterForRemoteNotifications());
        return Task.CompletedTask;
    }

    /// <summary>Converts the APNs <paramref name="deviceToken"/> to lowercase hex and publishes it.</summary>
    public void OnRegistered(NSData deviceToken)
    {
        ArgumentNullException.ThrowIfNull(deviceToken);

        // A registration asked for before the discard can still arrive: undo it until a signed-in account asks for a token.
        if (IsDiscarded)
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(static () => UIApplication.SharedApplication.UnregisterForRemoteNotifications());
            return;
        }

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

    // The system shows its question once; later calls answer with what the member chose. The asker cancels its token when
    // the account signs out or the session closes, also before there is anything to discard.
    private void AuthorizeAndRegister(CancellationToken asker)
        => UNUserNotificationCenter.Current.RequestAuthorization(
            UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound | UNAuthorizationOptions.Badge,
            (granted, _) =>
            {
                if (!granted)
                {
                    this.OnRegistrationFailed();
                    return;
                }

                // Signed out or discarded while the question was open: nothing is registered.
                if (!asker.IsCancellationRequested && !IsDiscarded)
                {
                    // UIKit requires remote-notification registration on the main thread.
                    NSRunLoop.Main.BeginInvokeOnMainThread(static () => UIApplication.SharedApplication.RegisterForRemoteNotifications());
                }
            });
}
