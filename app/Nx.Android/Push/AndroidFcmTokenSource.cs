// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Gms.Extensions;
using Android.Util;
using Firebase;
using Firebase.Messaging;
using Nx.Contracts.Identity;
using Nx.UI.Core.Abstractions;

namespace Nx.Android.Push;

/// <summary>
/// FCM token source for Android. Without <c>google-services.json</c> Firebase is not initialised: the source then
/// returns <see langword="null"/> and logs once. Tokens are never logged.
/// </summary>
public sealed class AndroidFcmTokenSource : IPushTokenSource
{
    private const string LogTag = "NxPush";

    private static AndroidFcmTokenSource? s_current;
    private static int s_loggedUnavailable;

    private readonly Context _context;

    /// <summary>Initializes a new <see cref="AndroidFcmTokenSource"/> and makes it the target of token rotation callbacks.</summary>
    public AndroidFcmTokenSource(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context.ApplicationContext ?? context;
        s_current = this;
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

            Java.Lang.Object? result = await FirebaseMessaging.Instance.Register().AsAsync<Java.Lang.Object>().ConfigureAwait(false);
            string? token = result?.ToString();
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogUnavailableOnce("FCM token unavailable: " + ex.GetType().Name);
            return null;
        }
    }

    /// <summary>Called by <see cref="MessagingService"/> when FCM (re)registers; fetches the current token and raises <see cref="TokenChanged"/>.</summary>
    internal static async Task NotifyRegisteredAsync()
    {
        AndroidFcmTokenSource? current = s_current;
        if (current is null)
        {
            return;
        }

        string? token = await current.GetTokenAsync().ConfigureAwait(false);
        if (token is not null)
        {
            NotifyTokenChanged(token);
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

    private static void LogUnavailableOnce(string message)
    {
        if (Interlocked.Exchange(ref s_loggedUnavailable, 1) == 0)
        {
            _ = Log.Warn(LogTag, message);
        }
    }
}
