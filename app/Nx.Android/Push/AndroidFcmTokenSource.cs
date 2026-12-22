// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Gms.Extensions;
using Android.Util;
using Firebase;
using Firebase.Messaging;
using Nx.Contracts.Identity.Push;
using Nx.UI.Core.Abstractions;

namespace Nx.Android.Push;

/// <summary>
/// FCM token source for Android. Without <c>google-services.json</c> Firebase is not initialised: the source then
/// returns <see langword="null"/> and logs once. Tokens are never logged. A discard that fails (no network) is kept as
/// a flag and completed at the next start or before the next token is handed out.
/// </summary>
public sealed class AndroidFcmTokenSource : IPushTokenSource
{
    private const string LogTag = "NxPush";

    private const string Preferences = "nx_push";
    private const string DiscardPendingKey = "discard_pending";

    private static readonly SemaphoreSlim s_discardGate = new(1, 1);
    private static AndroidFcmTokenSource? s_current;
    private static int s_loggedUnavailable;

    private readonly Context _context;

    /// <summary>Initializes a new <see cref="AndroidFcmTokenSource"/> and makes it the target of token rotation callbacks.</summary>
    public AndroidFcmTokenSource(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context.ApplicationContext ?? context;
        s_current = this;
        _ = this.RetryDiscardAsync();
    }

    /// <inheritdoc />
    public PushDeviceProvider Provider => PushDeviceProvider.Fcm;

    /// <inheritdoc />
    public PushDevicePlatform Platform => PushDevicePlatform.Android;

    /// <inheritdoc />
    public event EventHandler<string>? TokenChanged;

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
            await this.CompleteDiscardAsync(ct).ConfigureAwait(false);

            // Binding 126.0.2 marks GetToken() obsolete with no successor that returns the registration token:
            // Register() returns no token and OnRegistered only yields an installation id. Scoped, single suppression.
#pragma warning disable CS0618
            Java.Lang.Object? result = await FirebaseMessaging.Instance.GetToken().AsAsync<Java.Lang.Object>().ConfigureAwait(false);
#pragma warning restore CS0618
            string? token = result?.ToString();
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !this.IsDiscardPending())
        {
            LogUnavailableOnce("FCM token unavailable: " + ex.GetType().Name);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task DiscardTokenAsync(CancellationToken ct = default)
    {
        this.SetDiscardPending(true);
        await this.CompleteDiscardAsync(ct).ConfigureAwait(false);

        // Accounts still signed in register the new token.
        if (this.TokenChanged is not null
            && await this.GetTokenAsync(ct).ConfigureAwait(false) is string token)
        {
            this.TokenChanged?.Invoke(this, token);
        }
    }

    /// <summary>Raises <see cref="TokenChanged"/> for the current source.</summary>
    internal static void NotifyTokenChanged(string token)
    {
        if (!string.IsNullOrWhiteSpace(token))
        {
            s_current?.TokenChanged?.Invoke(s_current, token);
        }
    }

    private async Task RetryDiscardAsync()
    {
        try
        {
            await this.CompleteDiscardAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnavailableOnce("FCM token not discarded yet: " + ex.GetType().Name);
        }
    }

    private async Task CompleteDiscardAsync(CancellationToken ct)
    {
        await s_discardGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!this.IsDiscardPending() || FirebaseApp.GetApps(_context).Count == 0)
            {
                return;
            }

            // Marked obsolete together with GetToken() (see above), with no successor that ends a registration token.
#pragma warning disable CS0618
            _ = await FirebaseMessaging.Instance.DeleteToken().AsAsync<Java.Lang.Object>().ConfigureAwait(false);
#pragma warning restore CS0618
            this.SetDiscardPending(false);
        }
        finally
        {
            _ = s_discardGate.Release();
        }
    }

    private bool IsDiscardPending()
        => _context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.GetBoolean(DiscardPendingKey, false) == true;

    private void SetDiscardPending(bool pending)
    {
        using ISharedPreferencesEditor? editor = _context.GetSharedPreferences(Preferences, FileCreationMode.Private)?.Edit();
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
}
