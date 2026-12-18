// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// State of <c>/channels</c> and of the shell notice: the channel accounts of the organization, their live state
/// (event plus a 60 s poll, because a manager without the conversation permission never receives the event)
/// and the commands on them. One instance serves the whole app.
/// </summary>
public sealed class ChannelAccountsScreen : IDisposable
{
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(60);
    private static readonly string[] s_knownReasons =
    [
        "relogin", "disconnected", "listener_stopped", "listener_failed", "session_unreadable",
        "session_expired", "connect_failed", "reconnecting", "duplicate_connection",
    ];

    private readonly Func<IOmnichannelSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;

    private IOmnichannelSocketClient? _attached;
    private IDisposable? _subscription;
    private ITimer? _pollTimer;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live omnichannel client.</param>
    /// <param name="can">Permission check of the signed-in member.</param>
    /// <param name="time">Time source for the poll and the QR login time-outs.</param>
    public ChannelAccountsScreen(Func<IOmnichannelSocketClient?> client, Func<string, bool> can, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        _time = time;
        this.ZaloLogin = new ZaloLoginFlow(client, time, () => this.LoadAsync());
        this.ZaloLogin.Changed += this.RaiseChanged;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the QR login dialog state.</summary>
    public ZaloLoginFlow ZaloLogin { get; }

    /// <summary>Gets the accounts, accounts that need a new login first.</summary>
    public IReadOnlyList<OmniChannelAccountSnapshot> Rows { get; private set; } = [];

    /// <summary>Gets a value indicating whether the first load is running.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a command is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the last list request was refused.</summary>
    public bool IsForbidden { get; private set; }

    /// <summary>Gets a value indicating whether the member may manage channel accounts.</summary>
    public bool CanManage => _can(AdminPermissions.ChannelAccountManage);

    /// <summary>Gets the number of accounts that need a new login.</summary>
    public int NeedsReloginCount { get; private set; }

    /// <summary>Maps a state to the badge modifier and label key.</summary>
    public static (string CssModifier, string LabelKey) StateBadge(ChannelAccountState state)
        => state switch
        {
            ChannelAccountState.Connecting => ("info", "Channels_State_Connecting"),
            ChannelAccountState.Active => ("success", "Channels_State_Active"),
            ChannelAccountState.Degraded => ("warning", "Channels_State_Degraded"),
            ChannelAccountState.NeedsRelogin => ("danger", "Channels_State_NeedsRelogin"),
            ChannelAccountState.Disabled => ("neutral", "Channels_State_Disabled"),
            _ => ("neutral", "Channels_State_Unknown"),
        };

    /// <summary>Maps a connector reason code to a resource key; never returns server text.</summary>
    public static string? ReasonKey(string? stateReason)
    {
        if (string.IsNullOrEmpty(stateReason))
        {
            return null;
        }

        return Array.IndexOf(s_knownReasons, stateReason) >= 0 ? "Channels_Reason_" + stateReason : "Channels_Reason_Other";
    }

    /// <summary>Returns whether the reconnect command applies (the connector accepts it only for a degraded account).</summary>
    public static bool CanReconnect(OmniChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.State == ChannelAccountState.Degraded;
    }

    /// <summary>Returns whether the disconnect command applies.</summary>
    public static bool CanDisconnect(OmniChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.State is ChannelAccountState.Connecting or ChannelAccountState.Active or ChannelAccountState.Degraded;
    }

    /// <summary>Returns whether a new QR login of this account can be offered.</summary>
    public static bool CanRelogin(OmniChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Kind == ChannelKind.ZaloPersonal
            && row.State is ChannelAccountState.NeedsRelogin or ChannelAccountState.Disabled
            && OmniChannelCapabilities.ZaloRelogin;
    }

    /// <summary>Returns whether the row is a Zalo account that needs a login the server cannot start yet.</summary>
    public static bool NeedsUnavailableRelogin(OmniChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Kind == ChannelKind.ZaloPersonal
            && row.State is ChannelAccountState.NeedsRelogin or ChannelAccountState.Disabled
            && !OmniChannelCapabilities.ZaloRelogin;
    }

    /// <summary>Attaches to, or detaches from, the live connection; call whenever the session changed.</summary>
    public async Task SyncAsync()
    {
        IOmnichannelSocketClient? client = _client();
        if (client is null || !this.CanManage)
        {
            if (_attached is not null || this.Rows.Count > 0 || this.NeedsReloginCount > 0)
            {
                this.Detach();
                this.ZaloLogin.OnConnectionReplaced();
                this.Rows = [];
                this.NeedsReloginCount = 0;
                this.IsForbidden = false;
                this.ErrorKey = null;
                this.RaiseChanged();
            }

            return;
        }

        if (ReferenceEquals(client, _attached))
        {
            return;
        }

        this.Detach();
        _attached = client;
        _subscription = client.SubscribeOmniChannelAccountStatusChanged(this.OnStatusChanged);
        _pollTimer = _time.CreateTimer(this.OnPoll, null, s_poll, s_poll);
        this.ZaloLogin.OnConnectionReplaced();
        await this.LoadCoreAsync(showSkeleton: true, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Loads the account list.</summary>
    public Task LoadAsync(CancellationToken ct = default) => this.LoadCoreAsync(this.Rows.Count == 0, ct);

    /// <summary>Disconnects <paramref name="row"/>; the new state arrives from the server.</summary>
    public Task<bool> DisconnectAsync(OmniChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.MutateAsync(c => c.DisconnectOmniChannelAccountAsync(row.ChannelAccountId));
    }

    /// <summary>Reconnects the degraded <paramref name="row"/>; the new state arrives from the server.</summary>
    public Task<bool> ReconnectAsync(OmniChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.MutateAsync(c => c.ReconnectOmniChannelAccountAsync(row.ChannelAccountId));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Detach();
        this.ZaloLogin.Changed -= this.RaiseChanged;
        this.ZaloLogin.Dispose();
    }

    private async Task<bool> MutateAsync(Func<IOmnichannelSocketClient, Task<OpStatus>> send)
    {
        IOmnichannelSocketClient? client = _client();
        if (client is null || this.IsBusy)
        {
            return false;
        }

        this.IsBusy = true;
        this.ErrorKey = null;
        this.RaiseChanged();
        bool ok = false;
        try
        {
            OpStatus status = await send(client).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                ok = true;
            }
            else
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
        }
        finally
        {
            this.IsBusy = false;
        }

        string? failure = this.ErrorKey;
        await this.LoadCoreAsync(showSkeleton: false, CancellationToken.None).ConfigureAwait(false);
        if (failure is not null)
        {
            this.ErrorKey = failure;
            this.RaiseChanged();
        }

        return ok;
    }

    private async Task LoadCoreAsync(bool showSkeleton, CancellationToken ct)
    {
        IOmnichannelSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        this.IsLoading = showSkeleton && this.Rows.Count == 0;
        this.ErrorKey = null;
        this.IsForbidden = false;
        this.RaiseChanged();
        try
        {
            ListOmniChannelAccountsOutcome outcome = await client.ListOmniChannelAccountsAsync(ct).ConfigureAwait(false);
            if (outcome.IsOk)
            {
                this.SetRows(outcome.Accounts);
            }
            else
            {
                this.ErrorKey = ScreenErrors.ForStatus(outcome.Status);
                this.IsForbidden = outcome.Status == OpStatus.Forbidden;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
        }
        finally
        {
            this.IsLoading = false;
        }

        this.RaiseChanged();
    }

    private void OnPoll(object? state) => _ = this.LoadCoreAsync(showSkeleton: false, CancellationToken.None);

    private void OnStatusChanged(OmniChannelAccountSnapshot account)
    {
        List<OmniChannelAccountSnapshot> rows = [.. this.Rows];
        int index = rows.FindIndex(r => r.ChannelAccountId == account.ChannelAccountId);
        if (index >= 0)
        {
            rows[index] = account;
        }
        else
        {
            rows.Add(account);
        }

        this.SetRows(rows);
        this.RaiseChanged();
    }

    private void SetRows(IReadOnlyList<OmniChannelAccountSnapshot> rows)
    {
        this.Rows = [.. rows
            .OrderBy(static r => r.State == ChannelAccountState.NeedsRelogin ? 0 : 1)
            .ThenBy(static r => r.DisplayName, StringComparer.OrdinalIgnoreCase)];
        this.NeedsReloginCount = this.Rows.Count(static r => r.State == ChannelAccountState.NeedsRelogin);
    }

    private void Detach()
    {
        _subscription?.Dispose();
        _subscription = null;
        _pollTimer?.Dispose();
        _pollTimer = null;
        _attached = null;
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
