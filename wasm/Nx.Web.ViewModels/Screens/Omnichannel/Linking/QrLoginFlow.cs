// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;

namespace Nx.Web.ViewModels.Screens.Omnichannel.Linking;

/// <summary>Phase of the QR login dialog.</summary>
public enum QrLoginPhase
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

    /// <summary>The account is signed in and connects by itself a little later.</summary>
    StartingLater,

    /// <summary>The login was cancelled.</summary>
    Cancelled,

    /// <summary>The connector did not answer in time.</summary>
    NoResponse,

    /// <summary>The connection that carried the login was replaced.</summary>
    ConnectionLost,
}

/// <summary>
/// State machine of the QR login dialog. The QR image is a credential-in-waiting: it lives only in
/// <see cref="QrDataUri"/>, only in <see cref="QrLoginPhase.Pending"/>, and is never persisted or logged.
/// </summary>
public sealed class QrLoginFlow : IDisposable
{
    private const string DataUriPrefix = "data:image/png;base64,";
    private static readonly TimeSpan s_tick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_noResponse = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_hardLimit = TimeSpan.FromSeconds(180);

    private readonly Func<IChannelAccountSocketClient?> _client;
    private readonly TimeProvider _time;
    private readonly Func<Task> _onConnected;
    private readonly Dictionary<Guid, QrLoginSnapshot> _early = [];

    private IDisposable? _subscription;
    private ITimer? _tickTimer;
    private ITimer? _noResponseTimer;
    private ITimer? _hardLimitTimer;
    private long _expiresAtUnixMs;
    private bool _replied;
    private bool _serverTerminal;
    private int _generation;
    private Guid _proxyId;

    // The server's country when the running login was sent from abroad without a proxy, else empty; and the same
    // country once that login was refused.
    private string _sentFromAbroad = string.Empty;
    private string _refusedFromAbroad = string.Empty;

    /// <summary>Initializes the flow.</summary>
    /// <param name="client">Accessor of the live channel-account client.</param>
    /// <param name="time">Time source for the countdown and the time-outs.</param>
    /// <param name="onConnected">Called after an account connected, to reload the account list.</param>
    /// <param name="proxies">The organization's proxies; an own directory when none is shared.</param>
    public QrLoginFlow(Func<IChannelAccountSocketClient?> client, TimeProvider time, Func<Task> onConnected, ProxyDirectory? proxies = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(onConnected);
        _client = client;
        _time = time;
        _onConnected = onConnected;
        this.Proxies = proxies ?? new ProxyDirectory(client);
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the current phase.</summary>
    public QrLoginPhase Phase { get; private set; }

    /// <summary>Gets the platform being linked.</summary>
    public ChannelKind Kind { get; private set; }

    /// <summary>Gets the account being logged in again, or <see cref="Guid.Empty"/> when a new account is added.</summary>
    public Guid TargetAccountId { get; private set; }

    /// <summary>Gets the display name of the account being logged in again.</summary>
    public string TargetDisplayName { get; private set; } = string.Empty;

    /// <summary>Gets the proxies a new account can be given.</summary>
    public ProxyDirectory Proxies { get; }

    /// <summary>Gets a value indicating whether the dialog offers a proxy: a new account of a platform that takes one.</summary>
    public bool OffersProxy => this.TargetAccountId == Guid.Empty && ChannelCapabilitiesTable.For(this.Kind).EgressProxy;

    /// <summary>Gets or sets the proxy chosen for a new account; <see cref="Guid.Empty"/> is none.</summary>
    public Guid ProxyId
    {
        get => _proxyId;
        set
        {
            _proxyId = value;
            this.MustChooseProxy = false;
            this.AcknowledgedAbroad = false;
            this.Changed?.Invoke();
        }
    }

    /// <summary>
    /// Gets a value indicating whether the chosen proxy is gone and nothing else was chosen yet; no login starts until
    /// then, so that an account never goes out without the proxy that was asked for.
    /// </summary>
    public bool MustChooseProxy { get; private set; }

    /// <summary>Gets a value indicating whether the login can be started.</summary>
    public bool CanStart => this.Phase == QrLoginPhase.Warning && this.Acknowledged && !this.MustChooseProxy
        && (!this.OffersProxy || this.Proxies.IsRead)
        && !(this.ExpectsHomeCountry && this.HasNoProxy && this.Proxies.IsReading)
        && (!this.ShowsAbroadNotice || this.AcknowledgedAbroad);

    /// <summary>
    /// Gets a value indicating whether the first step warns that the server is abroad and no proxy is chosen or assigned.
    /// It asks for <see cref="AcknowledgedAbroad"/>; it never stops a login by itself.
    /// </summary>
    public bool ShowsAbroadNotice => this.Phase == QrLoginPhase.Warning && this.AbroadWithoutProxy;

    /// <summary>Gets or sets a value indicating whether the user goes on from abroad without a proxy.</summary>
    public bool AcknowledgedAbroad { get; set; }

    /// <summary>Gets a value indicating whether a login sent from abroad without a proxy was refused.</summary>
    public bool ShowsAbroadAdvice => this.Phase == QrLoginPhase.Failed && _refusedFromAbroad.Length > 0;

    private bool ExpectsHomeCountry
    {
        get
        {
            ChannelCapabilities platform = ChannelCapabilitiesTable.For(this.Kind);
            return platform.EgressProxy && platform.HomeCountry.Length > 0;
        }
    }

    private bool HasNoProxy => (this.TargetAccountId == Guid.Empty ? this.ProxyId : this.TargetProxyId) == Guid.Empty;

    // A list that was not read says nothing: the notice is a hint and stays away.
    private bool AbroadWithoutProxy => this.ExpectsHomeCountry && this.HasNoProxy && this.Proxies.IsRead
        && this.Proxies.ServerCountry.Length > 0
        && !string.Equals(this.Proxies.ServerCountry, ChannelCapabilitiesTable.For(this.Kind).HomeCountry, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the proxy of the account being logged in again, or <see cref="Guid.Empty"/>.</summary>
    public Guid TargetProxyId { get; private set; }

    /// <summary>Gets a value indicating whether the login ended because of the proxy.</summary>
    public bool FailedOnProxy { get; private set; }

    /// <summary>Gets or sets a value indicating whether the user acknowledged the terms-of-service warning.</summary>
    public bool Acknowledged { get; set; }

    /// <summary>Gets the QR as a <c>data:</c> URI; non-null only in <see cref="QrLoginPhase.Pending"/>.</summary>
    public string? QrDataUri { get; private set; }

    /// <summary>Gets the seconds until the QR expires.</summary>
    public int SecondsLeft { get; private set; }

    /// <summary>Gets the display name of the connected account.</summary>
    public string ConnectedName { get; private set; } = string.Empty;

    /// <summary>Gets the localization key of the failure, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the text of the failure; a text that names the platform takes its label.</summary>
    /// <param name="localize">Reads the text of a resource key.</param>
    public string ErrorText(Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(localize);
        return string.Format(CultureInfo.CurrentCulture, localize(this.ErrorKey ?? "Channels_Login_Failed"), localize(ChannelPresentationTable.For(this.Kind).KindLabelKey));
    }

    /// <summary>Gets the text of <see cref="ShowsAbroadNotice"/>.</summary>
    /// <param name="localize">Reads the text of a resource key.</param>
    public string AbroadNoticeText(Func<string, string> localize)
        => this.FormatAbroad(localize, "Channels_Login_Abroad", this.Proxies.ServerCountry);

    /// <summary>Gets the text of <see cref="ShowsAbroadAdvice"/>.</summary>
    /// <param name="localize">Reads the text of a resource key.</param>
    public string AbroadAdviceText(Func<string, string> localize)
        => this.FormatAbroad(localize, "Channels_Login_Abroad_Refused", _refusedFromAbroad);

    /// <summary>Gets the id of the running login, or <see cref="Guid.Empty"/>.</summary>
    public Guid LoginId { get; private set; }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Phase != QrLoginPhase.Closed;

    /// <summary>Opens the dialog on the warning step; a platform that is not linked by QR code is ignored.</summary>
    /// <param name="kind">The platform to link.</param>
    /// <param name="targetAccountId"><see cref="Guid.Empty"/> to add an account, else the account to log in again.</param>
    /// <param name="targetDisplayName">Display name of the target account.</param>
    /// <param name="targetProxyId">Proxy of the target account.</param>
    public void Open(ChannelKind kind, Guid targetAccountId, string targetDisplayName, Guid targetProxyId = default)
    {
        if (ChannelCapabilitiesTable.For(kind).Linking != AccountLinking.QrLogin
            || ChannelPresentationTable.For(kind).QrLogin is null)
        {
            return;
        }

        // Whatever is still out belongs to the dialog that was here before.
        _generation++;
        this.Reset();
        this.Kind = kind;
        this.TargetAccountId = targetAccountId;
        this.TargetDisplayName = targetDisplayName ?? string.Empty;
        this.Acknowledged = false;
        this.AcknowledgedAbroad = false;
        this.ProxyId = Guid.Empty;
        this.TargetProxyId = targetAccountId == Guid.Empty ? Guid.Empty : targetProxyId;
        this.SetPhase(QrLoginPhase.Warning);
        // An account without a proxy reads the list to learn where the server is.
        if (this.OffersProxy || this.TargetProxyId != Guid.Empty || this.ExpectsHomeCountry)
        {
            _ = this.Proxies.LoadAsync();
        }
    }

    /// <summary>Starts the login once the warning was acknowledged.</summary>
    public async Task StartAsync()
    {
        if (!this.CanStart)
        {
            return;
        }

        await this.StartCoreAsync().ConfigureAwait(false);
    }

    /// <summary>Starts a new login after a failed, expired or cancelled one.</summary>
    public async Task RetryAsync()
    {
        if (this.Phase is not (QrLoginPhase.Expired or QrLoginPhase.Declined or QrLoginPhase.Failed
            or QrLoginPhase.Cancelled or QrLoginPhase.NoResponse or QrLoginPhase.ConnectionLost))
        {
            return;
        }

        // Refused from abroad: a new account goes back to the step where a proxy can be chosen, ticks kept.
        if (this.ShowsAbroadAdvice && this.TargetAccountId == Guid.Empty)
        {
            _generation++;
            this.Reset();
            this.SetPhase(QrLoginPhase.Warning);
            if (!this.Proxies.IsRead)
            {
                await this.Proxies.LoadAsync().ConfigureAwait(false);
            }

            return;
        }

        Guid previous = this.LoginId;
        bool unfinished = previous != Guid.Empty && !_serverTerminal;
        int generation = ++_generation;
        if (unfinished)
        {
            await this.CancelQuietlyAsync(previous).ConfigureAwait(false);
            // Closed, opened again or pressed twice meanwhile: this press no longer stands for anything.
            if (generation != _generation)
            {
                return;
            }
        }

        await this.StartCoreAsync().ConfigureAwait(false);
    }

    /// <summary>Closes the dialog; cancels a login that is still running.</summary>
    public async Task CloseAsync()
    {
        Guid toCancel = Guid.Empty;
        if (this.Phase is QrLoginPhase.Starting or QrLoginPhase.Pending or QrLoginPhase.Scanned
            && this.LoginId != Guid.Empty)
        {
            toCancel = this.LoginId;
        }

        _generation++;
        this.Reset();
        this.SetPhase(QrLoginPhase.Closed);
        if (toCancel != Guid.Empty)
        {
            await this.CancelQuietlyAsync(toCancel).ConfigureAwait(false);
            await this.ReloadAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the proxies again when the open dialog offers a choice of them or needs the server's country; call after the
    /// list was forgotten.
    /// </summary>
    public Task ReadProxiesAsync()
        => this.Phase == QrLoginPhase.Warning && (this.OffersProxy || (this.ExpectsHomeCountry && this.HasNoProxy))
            ? this.Proxies.LoadAsync()
            : Task.CompletedTask;

    /// <summary>Called when the socket connection was replaced: events of the lost connection can never arrive.</summary>
    public void OnConnectionReplaced()
    {
        if (this.Phase is QrLoginPhase.Starting or QrLoginPhase.Pending or QrLoginPhase.Scanned)
        {
            _generation++;
            this.SetPhase(QrLoginPhase.ConnectionLost);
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
        IChannelAccountSocketClient? client = _client();
        this.Reset();
        if (client is null)
        {
            this.ErrorKey = ScreenErrors.Network;
            this.SetPhase(QrLoginPhase.Failed);
            return;
        }

        // Only "try again" gets here without the list: back to the step that shows it, and nothing is sent.
        if (this.OffersProxy && !this.Proxies.IsRead)
        {
            this.SetPhase(QrLoginPhase.Warning);
            await this.Proxies.LoadAsync().ConfigureAwait(false);
            return;
        }

        if (this.OffersProxy && this.ProxyId != Guid.Empty && this.Proxies.NameOf(this.ProxyId) is null)
        {
            this.ChooseAgain();
            return;
        }

        int generation = ++_generation;
        _sentFromAbroad = this.AbroadWithoutProxy ? this.Proxies.ServerCountry : string.Empty;
        this.SetPhase(QrLoginPhase.Starting);
        this.StartTimers();
        _subscription = client.SubscribeQrLoginUpdated(this.OnEvent);

        StartQrLoginOutcome outcome;
        Guid proxyId = this.OffersProxy ? this.ProxyId : Guid.Empty;
        try
        {
            outcome = proxyId == Guid.Empty
                ? await client.StartQrLoginAsync(this.Kind, this.TargetAccountId).ConfigureAwait(false)
                : await client.StartQrLoginAsync(this.Kind, this.TargetAccountId, proxyId).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            if (generation == _generation)
            {
                this.ErrorKey = ScreenErrors.ForException(ex);
                this.SetPhase(QrLoginPhase.Failed);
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
            bool gone = proxyId != Guid.Empty && outcome.Status == OpStatus.NotFound;
            if (gone)
            {
                this.ChooseAgain();
                await this.Proxies.LoadAsync().ConfigureAwait(false);
                return;
            }

            this.ErrorKey = ScreenErrors.ForStatus(outcome.Status);
            this.SetPhase(QrLoginPhase.Failed);
            return;
        }

        this.LoginId = outcome.LoginId;
        _replied = true;
        if (this.Phase == QrLoginPhase.Starting)
        {
            _noResponseTimer?.Dispose();
            _noResponseTimer = _time.CreateTimer(this.OnNoResponse, null, s_noResponse, Timeout.InfiniteTimeSpan);
        }

        if (_early.TryGetValue(outcome.LoginId, out QrLoginSnapshot? early))
        {
            _early.Clear();
            this.Apply(early);
        }
        else
        {
            _early.Clear();
        }
    }

    // Back to the choice, with the reason: nothing is sent until the administrator has chosen again.
    private void ChooseAgain()
    {
        _proxyId = Guid.Empty;
        this.AcknowledgedAbroad = false;
        this.MustChooseProxy = true;
        this.ErrorKey = "Channels_Proxy_Gone";
        this.SetPhase(QrLoginPhase.Warning);
    }

    private void OnEvent(QrLoginSnapshot evt)
    {
        if (!_replied)
        {
            if (this.Phase == QrLoginPhase.Starting)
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

    private void Apply(QrLoginSnapshot evt)
    {
        if (this.Phase is not (QrLoginPhase.Starting or QrLoginPhase.Pending or QrLoginPhase.Scanned))
        {
            return;
        }

        switch (evt.Status)
        {
            case QrLoginStatus.Starting:
                this.QrDataUri = null;
                this.SetPhase(QrLoginPhase.Starting);
                break;
            case QrLoginStatus.Pending:
                this.QrDataUri = IsBase64(evt.QrImagePngBase64) ? DataUriPrefix + evt.QrImagePngBase64 : null;
                if (evt.ExpiresAtUnixMs > 0)
                {
                    _expiresAtUnixMs = evt.ExpiresAtUnixMs;
                }

                _noResponseTimer?.Dispose();
                _noResponseTimer = null;
                this.RecomputeSeconds();
                this.SetPhase(QrLoginPhase.Pending);
                break;
            case QrLoginStatus.Scanned:
                this.QrDataUri = null;
                this.SetPhase(QrLoginPhase.Scanned);
                break;
            case QrLoginStatus.Connected:
                _serverTerminal = true;
                this.ConnectedName = evt.DisplayName;
                this.SetPhase(QrLoginPhase.Connected);
                _ = this.ReloadAsync();
                break;
            case QrLoginStatus.Expired:
                _serverTerminal = true;
                this.SetPhase(QrLoginPhase.Expired);
                break;
            case QrLoginStatus.Declined:
                _serverTerminal = true;
                this.SetPhase(QrLoginPhase.Declined);
                break;
            case QrLoginStatus.Cancelled:
                _serverTerminal = true;
                this.SetPhase(QrLoginPhase.Cancelled);
                break;
            case QrLoginStatus.AccountMismatch:
                _serverTerminal = true;
                this.ErrorKey = ChannelPresentationTable.For(this.Kind).QrLogin?.AccountMismatch ?? "Channels_Login_Failed";
                this.SetPhase(QrLoginPhase.Failed);
                break;
            case QrLoginStatus.Failed:
            case QrLoginStatus.NotFound:
            default:
                _serverTerminal = true;
                this.Fail(evt.Failure);
                break;
        }
    }

    private void Fail(QrLoginFailure failure)
    {
        // Not a failure for the person: the account is stored, so the list has it.
        if (failure == QrLoginFailure.StartingLater)
        {
            this.SetPhase(QrLoginPhase.StartingLater);
            _ = this.ReloadAsync();
            return;
        }

        this.FailedOnProxy = failure == QrLoginFailure.ProxyUnavailable;
        _refusedFromAbroad = failure is QrLoginFailure.ProviderRefused or QrLoginFailure.SessionNotConfirmed ? _sentFromAbroad : string.Empty;
        this.ErrorKey = failure switch
        {
            QrLoginFailure.ProxyUnavailable => "Channels_Login_ProxyUnavailable",
            QrLoginFailure.ProviderUnreachable => "Channels_Login_Unreachable",
            QrLoginFailure.ProviderRefused => "Channels_Login_Refused",
            QrLoginFailure.SessionNotConfirmed => "Channels_Login_SessionNotConfirmed",
            QrLoginFailure.AccountGone => "Channels_Login_AccountGone",
            QrLoginFailure.Interrupted => "Channels_Login_Interrupted",
            QrLoginFailure.None or QrLoginFailure.StartingLater or _ => "Channels_Login_Failed",
        };
        this.SetPhase(QrLoginPhase.Failed);
    }

    private string FormatAbroad(Func<string, string> localize, string key, string country)
    {
        ArgumentNullException.ThrowIfNull(localize);
        return string.Format(CultureInfo.CurrentCulture, localize(key), localize(ChannelPresentationTable.For(this.Kind).KindLabelKey), country);
    }

    private async Task ReloadAsync()
    {
        try
        {
            await _onConnected().ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            // The list keeps its previous rows; the next poll retries. The discarded task must not fault.
        }
    }

    private async Task CancelQuietlyAsync(Guid loginId)
    {
        IChannelAccountSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        try
        {
            _ = await client.CancelQrLoginAsync(loginId).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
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
        if (this.Phase is not (QrLoginPhase.Starting or QrLoginPhase.Pending or QrLoginPhase.Scanned))
        {
            return;
        }

        int before = this.SecondsLeft;
        this.RecomputeSeconds();
        if (this.Phase == QrLoginPhase.Pending && _expiresAtUnixMs > 0 && this.SecondsLeft == 0)
        {
            this.SetPhase(QrLoginPhase.Expired);
        }
        else if (before != this.SecondsLeft)
        {
            this.Changed?.Invoke();
        }
    }

    private void OnNoResponse(object? state)
    {
        if (this.Phase == QrLoginPhase.Starting)
        {
            this.SetPhase(QrLoginPhase.NoResponse);
        }
    }

    private void OnHardLimit(object? state)
    {
        if (this.Phase is QrLoginPhase.Starting or QrLoginPhase.Pending or QrLoginPhase.Scanned)
        {
            this.SetPhase(QrLoginPhase.Expired);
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
        this.FailedOnProxy = false;
        _sentFromAbroad = string.Empty;
        _refusedFromAbroad = string.Empty;
        _expiresAtUnixMs = 0;
        _replied = false;
        _serverTerminal = false;
        _early.Clear();
    }

    private void SetPhase(QrLoginPhase phase)
    {
        this.Phase = phase;
        if (phase != QrLoginPhase.Pending)
        {
            this.QrDataUri = null;
        }

        if (phase is not (QrLoginPhase.Starting or QrLoginPhase.Pending or QrLoginPhase.Scanned))
        {
            this.StopTimers();
            this.DisposeSubscription();
        }

        this.Changed?.Invoke();
    }
}
