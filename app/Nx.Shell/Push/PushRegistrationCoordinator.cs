// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Push.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Push;

/// <summary>
/// Registers this device's push token with the server after authentication and whenever the platform rotates it,
/// and unregisters it on explicit sign-out, discarding the platform token when the server cannot be told. Never blocks or throws into the UI thread; transient failures retry
/// with backoff. Tokens are never logged or persisted (only the server-issued device id is).
/// </summary>
public sealed class PushRegistrationCoordinator : IAsyncDisposable
{
    private static readonly TimeSpan[] s_defaultRetryDelays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromMinutes(5),
    ];

    private readonly IPushTokenSource _source;
    private readonly IPushDeviceSocketClient _client;
    private readonly IPushDeviceIdStore _store;
    private readonly string _scopeKey;
    private readonly string _appId;
    private readonly string _locale;
    private readonly TimeProvider _time;
    private readonly TimeSpan[] _retryDelays;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private int _generation;
    private volatile bool _attempted;
    private volatile bool _signedOut;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="PushRegistrationCoordinator"/>.</summary>
    public PushRegistrationCoordinator(
        IPushTokenSource source,
        IPushDeviceSocketClient client,
        IPushDeviceIdStore store,
        string scopeKey,
        string appId,
        string locale,
        TimeProvider? time = null,
        IReadOnlyList<TimeSpan>? retryDelays = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeKey);

        _source = source;
        _client = client;
        _store = store;
        _scopeKey = scopeKey;
        _appId = appId ?? string.Empty;
        _locale = locale ?? string.Empty;
        _time = time ?? TimeProvider.System;
        _retryDelays = retryDelays is null ? s_defaultRetryDelays : [.. retryDelays];
    }

    /// <summary>
    /// Begins listening for token rotation and registers the current token in the background.
    /// Call only after the session authenticated.
    /// </summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _source.TokenChanged += this.OnTokenChanged;
        this.Schedule(knownToken: null);
    }

    /// <summary>
    /// Unregisters this device and clears the stored device id. When the server does not confirm it, or
    /// <paramref name="ct"/> cuts the wait, the platform token is discarded instead. Never throws.
    /// </summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        _signedOut = true;
        _source.TokenChanged -= this.OnTokenChanged;
        _ = Interlocked.Increment(ref _generation);

        bool entered = false;
        bool confirmed = false;
        Guid? id = null;
        try
        {
            // Ends a registration or a retry that is still running.
            await _cts.CancelAsync().ConfigureAwait(false);
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            entered = true;
            id = await _store.LoadAsync(_scopeKey, ct).ConfigureAwait(false);
            if (id is Guid deviceId)
            {
                OpStatus status = await _client.UnregisterPushDeviceAsync(deviceId, ct).WaitAsync(ct).ConfigureAwait(false);
                confirmed = status == OpStatus.Ok;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Not reached, cancelled or disposed: handled below as unconfirmed.
        }

        try
        {
            // Read again without the caller's token: the wait above may have been cut before the id was read.
            id ??= await _store.LoadAsync(_scopeKey, CancellationToken.None).ConfigureAwait(false);
            await _store.SaveAsync(_scopeKey, null, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never surface push bookkeeping failures to the UI.
        }

        try
        {
            if (!confirmed && (_attempted || id is not null))
            {
                // Not bound to the caller's token: only the wait for it is.
                await _source.DiscardTokenAsync(CancellationToken.None).WaitAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The platform source keeps what it could not do and does it later.
        }
        finally
        {
            if (entered)
            {
                _ = _gate.Release();
            }
        }
    }

    /// <summary>Stops listening and cancels pending retries without unregistering (app shutdown).</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.TokenChanged -= this.OnTokenChanged;
        await _cts.CancelAsync().ConfigureAwait(false);
        _cts.Dispose();
        _gate.Dispose();
    }

    /// <summary>Registers now (used by tests to await completion); returns whether a registration succeeded.</summary>
    public Task<bool> RegisterNowAsync(string? knownToken = null)
        => this.RegisterWithRetryAsync(knownToken, Volatile.Read(ref _generation));

    private void OnTokenChanged(object? sender, string token)
    {
        if (!string.IsNullOrWhiteSpace(token))
        {
            this.Schedule(token);
        }
    }

    private void Schedule(string? knownToken)
    {
        if (_disposed)
        {
            return;
        }

        int generation = Interlocked.Increment(ref _generation);
        _ = Task.Run(() => this.RegisterWithRetryAsync(knownToken, generation));
    }

    private async Task<bool> RegisterWithRetryAsync(string? knownToken, int generation)
    {
        CancellationToken ct;
        try
        {
            ct = _cts.Token;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        try
        {
            for (int attempt = 0; ; attempt++)
            {
                if (ct.IsCancellationRequested || generation != Volatile.Read(ref _generation))
                {
                    return false;
                }

                if (await this.TryRegisterOnceAsync(knownToken, ct).ConfigureAwait(false) is bool done)
                {
                    return done;
                }

                if (attempt >= _retryDelays.Length)
                {
                    return false;
                }

                await Task.Delay(_retryDelays[attempt], _time, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Includes a coordinator disposed mid-flight; push bookkeeping must never reach the UI thread.
            return false;
        }
    }

    /// <summary>Returns true when registered, false when permanently not registrable (no token / invalid), null to retry.</summary>
    private async Task<bool?> TryRegisterOnceAsync(string? knownToken, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string? token = knownToken;
            if (string.IsNullOrWhiteSpace(token))
            {
                try
                {
                    token = await _source.GetTokenAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return null;
                }
            }

            if (string.IsNullOrWhiteSpace(token) || _signedOut)
            {
                return false;
            }

            _attempted = true;
            (OpStatus status, Guid deviceId) result;
            try
            {
                result = await _client
                    .RegisterPushDeviceAsync(_source.Provider, _source.Platform, token, _appId, _locale, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return null;
            }

            if (result.status == OpStatus.Ok)
            {
                await this.PersistDeviceIdAsync(result.deviceId, ct).ConfigureAwait(false);
                return true;
            }

            // Permanent refusals are not retried; everything else (rate limit, unavailable, fault) is transient.
            return result.status is OpStatus.Invalid or OpStatus.Forbidden or OpStatus.Unauthorized ? false : null;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    private async Task PersistDeviceIdAsync(Guid deviceId, CancellationToken ct)
    {
        try
        {
            Guid? previous = await _store.LoadAsync(_scopeKey, ct).ConfigureAwait(false);
            if (previous is Guid old && old != deviceId)
            {
                try
                {
                    _ = await _client.UnregisterPushDeviceAsync(old, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Best effort: the previous row only holds a rotated, dead token.
                }
            }

            await _store.SaveAsync(_scopeKey, deviceId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Persisting the id is an optimisation; registration itself succeeded.
        }
    }
}
