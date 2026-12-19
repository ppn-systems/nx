// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Phase of the Zalo QR login dialog.</summary>
public enum ZaloLoginPhase
{
    /// <summary>No dialog.</summary>
    Closed,

    /// <summary>Terms-of-service warning; waits for the acknowledgement.</summary>
    Warning,

    /// <summary>The login was requested; waiting for the QR.</summary>
    Starting,

    /// <summary>The QR is on screen.</summary>
    Pending,

    /// <summary>The QR was scanned; waiting for the confirmation on the phone.</summary>
    Scanned,

    /// <summary>The account is connected.</summary>
    Connected,

    /// <summary>The QR or the whole login expired.</summary>
    Expired,

    /// <summary>The user declined on the phone.</summary>
    Declined,

    /// <summary>The login failed.</summary>
    Failed,

    /// <summary>The login was cancelled.</summary>
    Cancelled,

    /// <summary>The connector did not answer in time.</summary>
    NoResponse,

    /// <summary>The connection that carried the login was replaced.</summary>
    ConnectionLost,
}

/// <summary>
/// State machine of the Zalo QR login dialog. The QR image is a credential-in-waiting: it lives only in
/// <see cref="QrDataUri"/>, only in <see cref="ZaloLoginPhase.Pending"/>, and is never persisted or logged.
/// </summary>
public sealed class ZaloLoginFlow : IDisposable
{
    private const string DataUriPrefix = "data:image/png;base64,";
    private static readonly TimeSpan s_tick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_noResponse = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_hardLimit = TimeSpan.FromSeconds(180);

    private readonly Func<IOmnichannelSocketClient?> _client;
    private readonly TimeProvider _time;
    private readonly Func<Task> _onConnected;
    private readonly Dictionary<Guid, ZaloQrLoginSnapshot> _early = [];

    private IDisposable? _subscription;
    private ITimer? _tickTimer;
    private ITimer? _noResponseTimer;
    private ITimer? _hardLimitTimer;
    private long _expiresAtUnixMs;
    private bool _replied;
    private bool _serverTerminal;
    private int _generation;

    /// <summary>Initializes the flow.</summary>
    /// <param name="client">Accessor of the live omnichannel client.</param>
    /// <param name="time">Time source for the countdown and the time-outs.</param>
    /// <param name="onConnected">Called after an account connected, to reload the account list.</param>
    public ZaloLoginFlow(Func<IOmnichannelSocketClient?> client, TimeProvider time, Func<Task> onConnected)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(onConnected);
        _client = client;
        _time = time;
        _onConnected = onConnected;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the current phase.</summary>
    public ZaloLoginPhase Phase { get; private set; }

    /// <summary>Gets the account being logged in again, or <see cref="Guid.Empty"/> when a new account is added.</summary>
    public Guid TargetAccountId { get; private set; }

    /// <summary>Gets the display name of the account being logged in again.</summary>
    public string TargetDisplayName { get; private set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the user acknowledged the terms-of-service warning.</summary>
    public bool Acknowledged { get; set; }

    /// <summary>Gets the QR as a <c>data:</c> URI; non-null only in <see cref="ZaloLoginPhase.Pending"/>.</summary>
    public string? QrDataUri { get; private set; }

    /// <summary>Gets the seconds until the QR expires.</summary>
    public int SecondsLeft { get; private set; }

    /// <summary>Gets the display name of the connected account.</summary>
    public string ConnectedName { get; private set; } = string.Empty;

    /// <summary>Gets the localization key of the failure, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the id of the running login, or <see cref="Guid.Empty"/>.</summary>
    public Guid LoginId { get; private set; }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Phase != ZaloLoginPhase.Closed;

    /// <summary>Opens the dialog on the warning step.</summary>
    /// <param name="targetAccountId"><see cref="Guid.Empty"/> to add an account, else the account to log in again.</param>
    /// <param name="targetDisplayName">Display name of the target account.</param>
    public void Open(Guid targetAccountId, string targetDisplayName)
    {
        this.Reset();
        this.TargetAccountId = targetAccountId;
        this.TargetDisplayName = targetDisplayName ?? string.Empty;
        this.Acknowledged = false;
        this.SetPhase(ZaloLoginPhase.Warning);
    }

    /// <summary>Starts the login once the warning was acknowledged.</summary>
    public async Task StartAsync()
    {
        if (this.Phase != ZaloLoginPhase.Warning || !this.Acknowledged)
        {
            return;
        }

        await this.StartCoreAsync().ConfigureAwait(false);
    }

    /// <summary>Starts a new login after a failed, expired or cancelled one.</summary>
    public async Task RetryAsync()
    {
        if (this.Phase is not (ZaloLoginPhase.Expired or ZaloLoginPhase.Declined or ZaloLoginPhase.Failed
            or ZaloLoginPhase.Cancelled or ZaloLoginPhase.NoResponse or ZaloLoginPhase.ConnectionLost))
        {
            return;
        }

        Guid previous = this.LoginId;
        bool unfinished = previous != Guid.Empty && !_serverTerminal;
        _generation++;
        if (unfinished)
        {
            await this.CancelQuietlyAsync(previous).ConfigureAwait(false);
        }

        await this.StartCoreAsync().ConfigureAwait(false);
    }

    /// <summary>Closes the dialog; cancels a login that is still running.</summary>
    public async Task CloseAsync()
    {
        Guid toCancel = Guid.Empty;
        if (this.Phase is ZaloLoginPhase.Starting or ZaloLoginPhase.Pending or ZaloLoginPhase.Scanned
            && this.LoginId != Guid.Empty)
        {
            toCancel = this.LoginId;
        }

        _generation++;
        this.Reset();
        this.SetPhase(ZaloLoginPhase.Closed);
        if (toCancel != Guid.Empty)
        {
            await this.CancelQuietlyAsync(toCancel).ConfigureAwait(false);
            await this.ReloadAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Called when the socket connection was replaced: events of the lost connection can never arrive.</summary>
    public void OnConnectionReplaced()
    {
        if (this.Phase is ZaloLoginPhase.Starting or ZaloLoginPhase.Pending or ZaloLoginPhase.Scanned)
        {
            _generation++;
            this.SetPhase(ZaloLoginPhase.ConnectionLost);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.QrDataUri = null;
        this.StopTimers();
        this.DisposeSubscription();
    }

    private static bool IsBase64(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (char c in value)
        {
            bool ok = c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '+' or '/' or '=';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private async Task StartCoreAsync()
    {
        IOmnichannelSocketClient? client = _client();
        this.Reset();
        if (client is null)
        {
            this.ErrorKey = ScreenErrors.Network;
            this.SetPhase(ZaloLoginPhase.Failed);
            return;
        }

        int generation = ++_generation;
        this.SetPhase(ZaloLoginPhase.Starting);
        this.StartTimers();
        _subscription = client.SubscribeZaloQrLoginUpdated(this.OnEvent);

        StartZaloQrLoginOutcome outcome;
        try
        {
            outcome = await client.StartZaloQrLoginAsync(this.TargetAccountId).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            if (generation == _generation)
            {
                this.ErrorKey = ScreenErrors.Network;
                this.SetPhase(ZaloLoginPhase.Failed);
            }

            return;
        }

        if (generation != _generation)
        {
            // Closed or replaced while the reply was in flight: do not leave a login running on the connector.
            if (outcome.IsOk)
            {
                await this.CancelQuietlyAsync(outcome.LoginId).ConfigureAwait(false);
                await this.ReloadAsync().ConfigureAwait(false);
            }

            return;
        }

        if (!outcome.IsOk)
        {
            this.ErrorKey = ScreenErrors.ForStatus(outcome.Status);
            this.SetPhase(ZaloLoginPhase.Failed);
            return;
        }

        this.LoginId = outcome.LoginId;
        _replied = true;
        if (this.Phase == ZaloLoginPhase.Starting)
        {
            _noResponseTimer?.Dispose();
            _noResponseTimer = _time.CreateTimer(this.OnNoResponse, null, s_noResponse, Timeout.InfiniteTimeSpan);
        }

        if (_early.TryGetValue(outcome.LoginId, out ZaloQrLoginSnapshot? early))
        {
            _early.Clear();
            this.Apply(early);
        }
        else
        {
            _early.Clear();
        }
    }

    private void OnEvent(ZaloQrLoginSnapshot evt)
    {
        if (!_replied)
        {
            if (this.Phase == ZaloLoginPhase.Starting)
            {
                _early[evt.LoginId] = evt;
            }

            return;
        }

        if (evt.LoginId == this.LoginId)
        {
            this.Apply(evt);
        }
    }

    private void Apply(ZaloQrLoginSnapshot evt)
    {
        if (this.Phase is not (ZaloLoginPhase.Starting or ZaloLoginPhase.Pending or ZaloLoginPhase.Scanned))
        {
            return;
        }

        switch (evt.Status)
        {
            case ZaloQrLoginStatus.Starting:
                this.QrDataUri = null;
                this.SetPhase(ZaloLoginPhase.Starting);
                break;
            case ZaloQrLoginStatus.Pending:
                this.QrDataUri = IsBase64(evt.QrImagePngBase64) ? DataUriPrefix + evt.QrImagePngBase64 : null;
                if (evt.ExpiresAtUnixMs > 0)
                {
                    _expiresAtUnixMs = evt.ExpiresAtUnixMs;
                }

                _noResponseTimer?.Dispose();
                _noResponseTimer = null;
                this.RecomputeSeconds();
                this.SetPhase(ZaloLoginPhase.Pending);
                break;
            case ZaloQrLoginStatus.Scanned:
                this.QrDataUri = null;
                this.SetPhase(ZaloLoginPhase.Scanned);
                break;
            case ZaloQrLoginStatus.Connected:
                _serverTerminal = true;
                this.ConnectedName = evt.DisplayName;
                this.SetPhase(ZaloLoginPhase.Connected);
                _ = this.ReloadAsync();
                break;
            case ZaloQrLoginStatus.Expired:
                _serverTerminal = true;
                this.SetPhase(ZaloLoginPhase.Expired);
                break;
            case ZaloQrLoginStatus.Declined:
                _serverTerminal = true;
                this.SetPhase(ZaloLoginPhase.Declined);
                break;
            case ZaloQrLoginStatus.Cancelled:
                _serverTerminal = true;
                this.SetPhase(ZaloLoginPhase.Cancelled);
                break;
            case ZaloQrLoginStatus.AccountMismatch:
                _serverTerminal = true;
                this.ErrorKey = "Channels_Login_AccountMismatch";
                this.SetPhase(ZaloLoginPhase.Failed);
                break;
            case ZaloQrLoginStatus.Failed:
            case ZaloQrLoginStatus.NotFound:
            default:
                _serverTerminal = true;
                this.ErrorKey = "Channels_Login_Failed";
                this.SetPhase(ZaloLoginPhase.Failed);
                break;
        }
    }

    private async Task ReloadAsync()
    {
        try
        {
            await _onConnected().ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex) || ex is OperationCanceledException)
        {
            // The list keeps its previous rows; the next poll retries. This callback has no caller token,
            // so a cancellation is a client-side time-out and must not fault the discarded task.
        }
    }

    private async Task CancelQuietlyAsync(Guid loginId)
    {
        IOmnichannelSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        try
        {
            _ = await client.CancelZaloQrLoginAsync(loginId).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            // The server-side command expires on its own after three minutes.
        }
    }

    private void StartTimers()
    {
        this.StopTimers();
        _tickTimer = _time.CreateTimer(this.OnTick, null, s_tick, s_tick);
        _hardLimitTimer = _time.CreateTimer(this.OnHardLimit, null, s_hardLimit, Timeout.InfiniteTimeSpan);
    }

    private void StopTimers()
    {
        _tickTimer?.Dispose();
        _noResponseTimer?.Dispose();
        _hardLimitTimer?.Dispose();
        _tickTimer = null;
        _noResponseTimer = null;
        _hardLimitTimer = null;
    }

    private void DisposeSubscription()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    private void OnTick(object? state)
    {
        if (this.Phase is not (ZaloLoginPhase.Starting or ZaloLoginPhase.Pending or ZaloLoginPhase.Scanned))
        {
            return;
        }

        int before = this.SecondsLeft;
        this.RecomputeSeconds();
        if (this.Phase == ZaloLoginPhase.Pending && _expiresAtUnixMs > 0 && this.SecondsLeft == 0)
        {
            this.SetPhase(ZaloLoginPhase.Expired);
        }
        else if (before != this.SecondsLeft)
        {
            this.Changed?.Invoke();
        }
    }

    private void OnNoResponse(object? state)
    {
        if (this.Phase == ZaloLoginPhase.Starting)
        {
            this.SetPhase(ZaloLoginPhase.NoResponse);
        }
    }

    private void OnHardLimit(object? state)
    {
        if (this.Phase is ZaloLoginPhase.Starting or ZaloLoginPhase.Pending or ZaloLoginPhase.Scanned)
        {
            this.SetPhase(ZaloLoginPhase.Expired);
        }
    }

    private void RecomputeSeconds()
    {
        if (_expiresAtUnixMs <= 0)
        {
            this.SecondsLeft = 0;
            return;
        }

        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        long left = _expiresAtUnixMs - now;
        this.SecondsLeft = left <= 0 ? 0 : (int)Math.Ceiling(left / 1000d);
    }

    private void Reset()
    {
        this.StopTimers();
        this.DisposeSubscription();
        this.QrDataUri = null;
        this.LoginId = Guid.Empty;
        this.SecondsLeft = 0;
        this.ConnectedName = string.Empty;
        this.ErrorKey = null;
        _expiresAtUnixMs = 0;
        _replied = false;
        _serverTerminal = false;
        _early.Clear();
    }

    private void SetPhase(ZaloLoginPhase phase)
    {
        this.Phase = phase;
        if (phase != ZaloLoginPhase.Pending)
        {
            this.QrDataUri = null;
        }

        if (phase is not (ZaloLoginPhase.Starting or ZaloLoginPhase.Pending or ZaloLoginPhase.Scanned))
        {
            this.StopTimers();
            this.DisposeSubscription();
        }

        this.Changed?.Invoke();
    }
}
