// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Gms.Extensions;
using Android.Net;
using Android.Util;
using Firebase;
using Firebase.Messaging;
using Nx.Contracts.Identity.Push;
using Nx.UI.Core.Abstractions;

namespace Nx.Android.Push;

/// <summary>
/// FCM token source for Android. Without <c>google-services.json</c> Firebase is not initialised: the source then
/// returns <see langword="null"/> and logs once. Tokens are never logged. A discard that fails (no network) is kept as
/// a flag and retried while the process lives (capped backoff, and when the network returns), from every process start
/// and before the next token is handed out. Nothing is scheduled that would outlive the process.
/// </summary>
public sealed class AndroidFcmTokenSource : IPushTokenSource
{
    private const string LogTag = "NxPush";

    private const string Preferences = "nx_push";
    private const string DiscardPendingKey = "discard_pending";

    private static readonly TimeSpan s_deleteLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_firstRetry = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_longestRetry = TimeSpan.FromMinutes(5);
    private static readonly SemaphoreSlim s_discardGate = new(1, 1);
    private static readonly SemaphoreSlim s_networkReturned = new(0, 1);
    private static readonly Lock s_wakeLock = new();
    private static AndroidFcmTokenSource? s_current;
    private static NetworkWatcher? s_watcher;
    private static int s_retrying;
    private static int s_loggedUnavailable;

    private readonly Context _context;

    /// <summary>Initializes a new <see cref="AndroidFcmTokenSource"/> and makes it the target of token rotation callbacks.</summary>
    public AndroidFcmTokenSource(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context.ApplicationContext ?? context;
        s_current = this;
        ResumePendingDiscard(_context);
    }

    /// <inheritdoc />
    public PushDeviceProvider Provider => PushDeviceProvider.Fcm;

    /// <inheritdoc />
    public PushDevicePlatform Platform => PushDevicePlatform.Android;

    // Shared by every instance: a re-created activity builds a new source while sessions still listen to the old one.
    private static event EventHandler<string>? SharedTokenChanged;

    /// <inheritdoc />
    public event EventHandler<string>? TokenChanged
    {
        add => SharedTokenChanged += value;
        remove => SharedTokenChanged -= value;
    }

    /// <inheritdoc />
    public async ValueTask<string?> GetTokenAsync(CancellationToken ct = default)
    {
        try
        {
            if (FirebaseApp.GetApps(_context).Count == 0)
            {
                LogUnavailableOnce("Firebase is not configured (google-services.json missing); push is disabled.");
                return null;
            }

            // Never hand out a token that a sign-out asked to discard: a failure throws, and the caller retries.
            await CompleteDiscardAsync(_context, ct).ConfigureAwait(false);

            // Binding 126.0.2 marks GetToken() obsolete with no successor that returns the registration token:
            // Register() returns no token and OnRegistered only yields an installation id. Scoped, single suppression.
#pragma warning disable CS0618
            Java.Lang.Object? result = await FirebaseMessaging.Instance.GetToken().AsAsync<Java.Lang.Object>().ConfigureAwait(false);
#pragma warning restore CS0618
            string? token = result?.ToString();
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !IsDiscardPending(_context))
        {
            LogUnavailableOnce("FCM token unavailable: " + ex.GetType().Name);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task DiscardTokenAsync(CancellationToken ct = default)
    {
        SetDiscardPending(_context, true);
        try
        {
            await CompleteDiscardAsync(_context, ct).ConfigureAwait(false);
        }
        finally
        {
            // Keeps trying when the delete above failed; does nothing when it succeeded.
            ResumePendingDiscard(_context);
        }
    }

    /// <summary>
    /// Retries a discard that is still pending, now and until it succeeds or the process ends. Cheap and safe to call
    /// from any start of the process.
    /// </summary>
    internal static void ResumePendingDiscard(Context context)
    {
        Context application = context.ApplicationContext ?? context;
        if (!IsDiscardPending(application))
        {
            return;
        }

        WatchNetwork(application);
        if (Interlocked.Exchange(ref s_retrying, 1) == 0)
        {
            _ = Task.Run(() => RetryDiscardAsync(application));
        }
    }

    /// <summary>Raises <see cref="TokenChanged"/>.</summary>
    internal static void NotifyTokenChanged(string token)
    {
        if (!string.IsNullOrWhiteSpace(token))
        {
            SharedTokenChanged?.Invoke(s_current, token);
        }
    }

    private static async Task RetryDiscardAsync(Context context)
    {
        TimeSpan delay = s_firstRetry;
        try
        {
            while (IsDiscardPending(context))
            {
                try
                {
                    await CompleteDiscardAsync(context, CancellationToken.None).ConfigureAwait(false);
                }

                // A cancelled Firebase task is a failed attempt too: leaving the loop would restart it with no wait.
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LogUnavailableOnce("FCM token not discarded yet: " + ex.GetType().Name);
                }

                if (!IsDiscardPending(context))
                {
                    return;
                }

                bool networkReturned = await s_networkReturned.WaitAsync(delay).ConfigureAwait(false);
                delay = networkReturned ? s_firstRetry : TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, s_longestRetry.Ticks));
            }
        }
        finally
        {
            _ = Interlocked.Exchange(ref s_retrying, 0);

            // A discard asked for while this loop was ending gets a loop of its own.
            ResumePendingDiscard(context);
        }
    }

    private static async Task CompleteDiscardAsync(Context context, CancellationToken ct)
    {
        await s_discardGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!IsDiscardPending(context))
            {
                return;
            }

            // Without Firebase no token was ever issued.
            if (FirebaseApp.GetApps(context).Count > 0)
            {
                // Marked obsolete together with GetToken() (see above), with no successor that ends a registration token.
                // Bounded: a delete that never ends must not hold the gate for good.
#pragma warning disable CS0618
                _ = await FirebaseMessaging.Instance.DeleteToken().AsAsync<Java.Lang.Object>()
                    .WaitAsync(s_deleteLimit, ct).ConfigureAwait(false);
#pragma warning restore CS0618
            }

            SetDiscardPending(context, false);
        }
        finally
        {
            _ = s_discardGate.Release();
        }

        _ = Task.Run(AnnounceNewTokenAsync, CancellationToken.None);
    }

    // Accounts still signed in register the new token.
    private static async Task AnnounceNewTokenAsync()
    {
        try
        {
            if (SharedTokenChanged is not null && s_current is { } source
                && await source.GetTokenAsync(CancellationToken.None).ConfigureAwait(false) is string token)
            {
                NotifyTokenChanged(token);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnavailableOnce("FCM token unavailable: " + ex.GetType().Name);
        }
    }

    private static void WatchNetwork(Context context)
    {
        lock (s_wakeLock)
        {
            if (s_watcher is not null || context.GetSystemService(Context.ConnectivityService) is not ConnectivityManager manager)
            {
                return;
            }

            // Registered once and kept for the life of the process.
            s_watcher = new NetworkWatcher();
            manager.RegisterDefaultNetworkCallback(s_watcher);
        }
    }

    private static bool IsDiscardPending(Context context)
        => context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.GetBoolean(DiscardPendingKey, false) == true;

    private static void SetDiscardPending(Context context, bool pending)
    {
        using ISharedPreferencesEditor? editor = context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.Edit();
        _ = editor?.PutBoolean(DiscardPendingKey, pending);
        _ = editor?.Commit();
    }

    private static void LogUnavailableOnce(string message)
    {
        if (Interlocked.Exchange(ref s_loggedUnavailable, 1) == 0)
        {
            _ = Log.Warn(LogTag, message);
        }
    }

    private sealed class NetworkWatcher : ConnectivityManager.NetworkCallback
    {
        public override void OnAvailable(Network network)
        {
            lock (s_wakeLock)
            {
                if (s_networkReturned.CurrentCount == 0)
                {
                    _ = s_networkReturned.Release();
                }
            }
        }
    }
}
