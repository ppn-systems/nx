// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Socket.Connection;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Web.ViewModels.Screens.Omnichannel.Linking;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Omnichannel;

/// <summary>
/// State of <c>/channels</c> and of the shell notice: the channel accounts of the organization, their live state
/// (event plus a 60 s poll, because a manager without the conversation permission never receives the event)
/// and the commands on them. One instance serves the whole app.
/// </summary>
public sealed class ChannelAccountsScreen : IDisposable
{
    private static readonly TimeSpan s_poll = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_degradedPatience = TimeSpan.FromMinutes(10);
    private static readonly string[] s_knownReasons =
    [
        "relogin", "disconnected", "listener_stopped", "listener_failed", "session_unreadable",
        "session_expired", "connect_failed", "reconnecting", "duplicate_connection",
        "auth_expired", "page_token_missing", "page_token_unreadable", "proxy_unavailable",
    ];

    private readonly ScreenCommand _command = new();
    private readonly Func<IChannelAccountSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;

    private readonly ClientSubscription<IChannelAccountSocketClient> _push;
    private QrLoginPhase _qrPhase;
    private ITimer? _pollTimer;

    // Latest-wins bookkeeping (single-threaded WebAssembly: no locks).
    private bool _loading;
    private bool _rerun;
    private TaskCompletionSource? _followUp;
    private long _revision;
    private readonly Dictionary<Guid, long> _pushedAt = [];
    private int _generation;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">Accessor of the live channel-account client.</param>
    /// <param name="can">Permission check of the signed-in member.</param>
    /// <param name="time">Time source for the poll and the QR login time-outs.</param>
    /// <param name="operations">Optional accessor of the live channel operations client.</param>
    public ChannelAccountsScreen(
        Func<IChannelAccountSocketClient?> client,
        Func<string, bool> can,
        TimeProvider time,
        Func<IChannelOperationSocketClient?>? operations = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        _time = time;
        _push = new(pushing => pushing.SubscribeChannelAccountStatusChanged(this.OnStatusChanged));
        this.Proxies = new ProxyDirectory(client);
        this.Proxies.Changed += this.RaiseChanged;
        this.ProxyChange = new AccountProxyFlow(client, this.Proxies, () => this.LoadAsync());
        this.ProxyChange.Changed += this.RaiseChanged;
        this.QrLogin = new QrLoginFlow(client, time, () => this.LoadAsync(), this.Proxies);
        this.QrLogin.Changed += this.OnQrLoginChanged;
        this.TokenConnect = new AccessTokenConnectFlow(client, () => this.LoadAsync());
        this.TokenConnect.Changed += this.RaiseChanged;
        Func<IChannelOperationSocketClient?> opAccessor = operations ?? (static () => null);
        this.AccountControl = new ChannelAccountControlFlow(opAccessor);
        this.AccountControl.Changed += this.RaiseChanged;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the platforms an account can be connected for, as the portal offers them.</summary>
    public IReadOnlyList<ChannelPresentation> Platforms { get; init; } = ChannelPresentationTable.All;

    /// <summary>Gets the QR login dialog state.</summary>
    public QrLoginFlow QrLogin { get; }

    /// <summary>Gets the access-token connect dialog state.</summary>
    public AccessTokenConnectFlow TokenConnect { get; }

    /// <summary>Gets the account control dialog state.</summary>
    public ChannelAccountControlFlow AccountControl { get; }

    /// <summary>Gets the proxies of the organization, read only when something needs them.</summary>
    public ProxyDirectory Proxies { get; }

    /// <summary>Gets the change-proxy dialog state.</summary>
    public AccountProxyFlow ProxyChange { get; }

    /// <summary>Gets the accounts, those that need attention first.</summary>
    public IReadOnlyList<ChannelAccountSnapshot> Rows { get; private set; } = [];

    /// <summary>Gets a value indicating whether the first load is running.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a command is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether <see cref="Rows"/> came from the server over the current connection.</summary>
    public bool HasLoaded { get; private set; }

    /// <summary>Gets a value indicating whether a list request is running.</summary>
    public bool IsFetching => _loading;

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the last list request was refused.</summary>
    public bool IsForbidden { get; private set; }

    /// <summary>Gets a value indicating whether the member may manage channel accounts.</summary>
    public bool CanManage => _can(AdminPermissions.ChannelAccountManage);

    /// <summary>Gets the number of accounts that need attention now; read it again as time passes.</summary>
    public int AttentionCount => this.Rows.Count(this.NeedsAttention);

    /// <summary>
    /// The one rule for an account that needs attention: it needs a new login, no connector serves it, or it has been
    /// degraded for ten minutes. The navigation badge, the shell banner, the sort order and the overview all use it.
    /// </summary>
    public bool NeedsAttention(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.State == ChannelAccountState.NeedsRelogin
            || row.IsUnserved
            || (row.State == ChannelAccountState.Degraded
                && row.DownSinceUnixMs != 0
                && _time.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(row.DownSinceUnixMs) >= s_degradedPatience);
    }

    /// <summary>Maps a row to its badge: an account that no connector serves says so in place of its state.</summary>
    public static (string CssModifier, string LabelKey) RowBadge(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.IsUnserved ? ("danger", "Channels_State_Unserved") : StateBadge(row.State);
    }

    /// <summary>
    /// The line under the state: since when the account is down, otherwise when it last connected. The time is 0 when the
    /// text has none.
    /// </summary>
    public static (string LabelKey, long UnixMs) ConnectionLine(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.DownSinceUnixMs != 0)
        {
            return ("Channels_DownSince", row.DownSinceUnixMs);
        }

        return row.LastConnectedAtUnixMs == 0
            ? ("Channels_NeverConnected", 0)
            : ("Channels_LastConnected", row.LastConnectedAtUnixMs);
    }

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

    /// <summary>Returns whether the account is down because of its proxy.</summary>
    public static bool BlamesProxy(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.StateReason == "proxy_unavailable";
    }

    /// <summary>Returns how the platform of the row is linked, read from the capability table (<see cref="AccountLinking.None"/> for an undefined kind).</summary>
    public static AccountLinking LinkingOf(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ChannelCapabilitiesTable.For(row.Kind).Linking;
    }

    /// <summary>Returns whether the reconnect command applies (only a platform with a connector session, and only while degraded).</summary>
    public static bool CanReconnect(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LinkingOf(row) == AccountLinking.QrLogin && row.State == ChannelAccountState.Degraded;
    }

    /// <summary>Returns whether the access token of the row can be replaced (platforms linked by access token, any state).</summary>
    public static bool CanUpdateToken(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LinkingOf(row) == AccountLinking.AccessToken;
    }

    /// <summary>Returns whether the hint that the stored access token was rejected applies.</summary>
    public static bool ShowsTokenRejectedHint(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LinkingOf(row) == AccountLinking.AccessToken && row.State == ChannelAccountState.NeedsRelogin;
    }

    /// <summary>Returns the resource key of the note shown when disconnecting the row, or null when there is none.</summary>
    public static string? DisconnectNoteKey(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LinkingOf(row) == AccountLinking.AccessToken ? ChannelPresentationTable.For(row.Kind).AccessToken?.DisconnectNote : null;
    }

    /// <summary>Returns whether the disconnect command applies.</summary>
    public static bool CanDisconnect(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.State is ChannelAccountState.Connecting or ChannelAccountState.Active or ChannelAccountState.Degraded;
    }

    /// <summary>Returns whether a new QR login of this account can be offered.</summary>
    public static bool CanRelogin(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return LinkingOf(row) == AccountLinking.QrLogin
            && row.State is ChannelAccountState.NeedsRelogin or ChannelAccountState.Disabled;
    }

    /// <summary>Attaches to, or detaches from, the live connection; call whenever the session changed.</summary>
    public async Task SyncAsync()
    {
        IChannelAccountSocketClient? client = _client();
        if (client is null || !this.CanManage)
        {
            if (_push.Client is not null || this.Rows.Count > 0)
            {
                this.Detach();
                this.QrLogin.OnConnectionReplaced();
                this.TokenConnect.OnConnectionReplaced();
                this.AccountControl.Close();
                this.ProxyChange.Close();
                this.Proxies.Clear();
                this.Rows = [];
                this.HasLoaded = false;
                this.IsForbidden = false;
                this.ErrorKey = null;
                this.IsLoading = false;
                this.RaiseChanged();
            }

            return;
        }

        if (ReferenceEquals(client, _push.Client))
        {
            return;
        }

        this.Detach();
        // What the old connection listed is not yet confirmed by the new one.
        this.HasLoaded = false;
        _generation++;
        _push.Attach(client);
        _pollTimer = _time.CreateTimer(this.OnPoll, null, s_poll, s_poll);
        this.QrLogin.OnConnectionReplaced();
        this.TokenConnect.OnConnectionReplaced();
        this.AccountControl.Close();
        this.ProxyChange.Close();
        this.Proxies.Clear();
        _ = this.QrLogin.ReadProxiesAsync();
        await this.LoadCoreAsync(showSkeleton: true, CancellationToken.None, explicitLoad: true).ConfigureAwait(false);
    }

    /// <summary>Reads the proxy names the rows need; rows without a proxy cost no request.</summary>
    public Task NameProxiesAsync()
        => this.CanManage
            ? this.Proxies.NameAsync(this.Rows.Where(AccountProxyFlow.Supports).Select(static r => r.EgressProxyId))
            : Task.CompletedTask;

    /// <summary>Loads the account list.</summary>
    /// <param name="ct">Cancels only this caller's wait; the shared request keeps running for the screen.</param>
    public Task LoadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return this.LoadCoreAsync(this.Rows.Count == 0, ct, explicitLoad: true);
    }

    /// <summary>Loads the account list unless a load is already running; the overview calls this when it opens.</summary>
    public Task RefreshAsync() => this.LoadCoreAsync(showSkeleton: false, CancellationToken.None, explicitLoad: false);

    /// <summary>Disconnects <paramref name="row"/>; the new state arrives from the server.</summary>
    public Task<bool> DisconnectAsync(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.MutateAsync(c => c.DisconnectChannelAccountAsync(row.ChannelAccountId));
    }

    /// <summary>Reconnects the degraded <paramref name="row"/>; the new state arrives from the server.</summary>
    public Task<bool> ReconnectAsync(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return this.MutateAsync(c => c.ReconnectChannelAccountAsync(row.ChannelAccountId));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Detach();
        this.QrLogin.Changed -= this.OnQrLoginChanged;
        this.QrLogin.Dispose();
        this.TokenConnect.Changed -= this.RaiseChanged;
        this.TokenConnect.Dispose();
        this.AccountControl.Changed -= this.RaiseChanged;
        this.AccountControl.Dispose();
        this.ProxyChange.Changed -= this.RaiseChanged;
        this.Proxies.Changed -= this.RaiseChanged;
    }

    private async Task<bool> MutateAsync(Func<IChannelAccountSocketClient, Task<OpStatus>> send)
    {
        IChannelAccountSocketClient? client = _client();
        if (client is null || this.IsBusy)
        {
            return false;
        }

        bool ok = await _command.RunAsync(
            () => send(client),
            k => this.ErrorKey = k,
            CancellationToken.None,
            started: this.RaiseChanged).ConfigureAwait(false);

        string? failure = this.ErrorKey;
        await this.LoadCoreAsync(showSkeleton: false, CancellationToken.None, explicitLoad: true).ConfigureAwait(false);
        if (failure is not null)
        {
            this.ErrorKey = failure;
            this.RaiseChanged();
        }

        return ok;
    }

    // At most one list request runs at a time. A poll never queues behind a running load; an explicit load
    // (sync, command reload, picker or QR login callback) arriving meanwhile is answered by exactly one follow-up
    // load, so a command's reload is never lost.
    // The shared request never carries a caller's token: a caller's token only ends that caller's own wait.
    private Task LoadCoreAsync(bool showSkeleton, CancellationToken ct, bool explicitLoad)
    {
        Task shared;
        if (_loading)
        {
            if (!explicitLoad)
            {
                return Task.CompletedTask;
            }

            _rerun = true;
            _followUp ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            shared = _followUp.Task;
        }
        else
        {
            _loading = true;
            shared = this.RunLoadsAsync(showSkeleton);
        }

        return ct.CanBeCanceled ? shared.WaitAsync(ct) : shared;
    }

    private async Task RunLoadsAsync(bool showSkeleton)
    {
        try
        {
            TaskCompletionSource? waiting = null;
            bool skeleton = showSkeleton;
            while (true)
            {
                _rerun = false;
                try
                {
                    await this.LoadOnceAsync(skeleton).ConfigureAwait(false);
                }
                finally
                {
                    _ = waiting?.TrySetResult();
                }

                if (!_rerun)
                {
                    break;
                }

                waiting = _followUp;
                _followUp = null;
                skeleton = false;
            }
        }
        finally
        {
            _loading = false;
            _rerun = false;
            _ = _followUp?.TrySetResult();
            _followUp = null;
        }
    }

    private async Task LoadOnceAsync(bool showSkeleton)
    {
        IChannelAccountSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        int generation = _generation;
        long started = _revision;
        this.IsLoading = showSkeleton && this.Rows.Count == 0;
        this.ErrorKey = null;
        this.IsForbidden = false;
        this.RaiseChanged();
        bool discarded = false;
        try
        {
            ListChannelAccountsOutcome outcome = await client.ListChannelAccountsAsync(CancellationToken.None).ConfigureAwait(false);
            if (generation != _generation || !ReferenceEquals(client, _client()))
            {
                // The connection was replaced while the request ran: the new connection's own load owns the state.
                discarded = true;
                return;
            }

            if (outcome.IsOk)
            {
                this.SetRows(this.MergeWithPushes(outcome.Accounts, started));
                this.HasLoaded = true;
                this.PrunePushes(started);
            }
            else
            {
                this.ErrorKey = ScreenErrors.ForStatus(outcome.Status);
                this.IsForbidden = outcome.Status == OpStatus.Forbidden;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            // No caller token reaches the request, so a cancellation is a transport failure.
            if (generation != _generation)
            {
                discarded = true;
                return;
            }

            this.ErrorKey = ScreenErrors.ForException(ex);
            this.IsForbidden = RequestRejectionMapper.ToStatus(ex) == OpStatus.Forbidden;
        }
        finally
        {
            if (!discarded && generation == _generation)
            {
                this.IsLoading = false;
            }
        }

        this.RaiseChanged();
    }

    // A response only reflects the server before the request was sent: a row pushed after that point is newer.
    private List<ChannelAccountSnapshot> MergeWithPushes(IReadOnlyList<ChannelAccountSnapshot> response, long started)
    {
        Dictionary<Guid, ChannelAccountSnapshot> local = [];
        foreach (ChannelAccountSnapshot row in this.Rows)
        {
            local[row.ChannelAccountId] = row;
        }

        List<ChannelAccountSnapshot> merged = new(response.Count);
        HashSet<Guid> seen = [];
        foreach (ChannelAccountSnapshot account in response)
        {
            _ = seen.Add(account.ChannelAccountId);
            bool newerLocally = _pushedAt.TryGetValue(account.ChannelAccountId, out long at) && at > started;
            merged.Add(newerLocally && local.TryGetValue(account.ChannelAccountId, out ChannelAccountSnapshot? current)
                ? current
                : account);
        }

        foreach (KeyValuePair<Guid, ChannelAccountSnapshot> pair in local)
        {
            // Absent from the response: kept only when pushed after the request (a just-created account); otherwise deleted.
            if (!seen.Contains(pair.Key) && _pushedAt.TryGetValue(pair.Key, out long at) && at > started)
            {
                merged.Add(pair.Value);
            }
        }

        return merged;
    }

    private void PrunePushes(long started)
    {
        List<Guid> stale = [];
        foreach (KeyValuePair<Guid, long> pair in _pushedAt)
        {
            if (pair.Value <= started)
            {
                stale.Add(pair.Key);
            }
        }

        foreach (Guid id in stale)
        {
            _ = _pushedAt.Remove(id);
        }
    }

    private void OnPoll(object? state) => _ = this.RunPollAsync();

    private async Task RunPollAsync()
    {
        try
        {
            await this.LoadCoreAsync(showSkeleton: false, CancellationToken.None, explicitLoad: false).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            // Show the error and keep the rows.
            this.ErrorKey = ScreenErrors.ForException(ex);
            this.IsLoading = false;
            this.RaiseChanged();
        }
    }

    private void OnStatusChanged(ChannelAccountSnapshot account)
    {
        _pushedAt[account.ChannelAccountId] = ++_revision;
        List<ChannelAccountSnapshot> rows = [.. this.Rows];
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

    private void SetRows(IReadOnlyList<ChannelAccountSnapshot> rows)
    {
        this.Rows = [.. rows
            .OrderBy(r => this.NeedsAttention(r) ? 0 : 1)
            .ThenBy(static r => r.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    private void Detach()
    {
        _push.Detach();
        _pollTimer?.Dispose();
        _pollTimer = null;
        _generation++;
        _pushedAt.Clear();
    }

    // The dialog renders its own countdown and QR; the channel page only depends on the phase of the login.
    private void OnQrLoginChanged()
    {
        if (this.QrLogin.Phase != _qrPhase)
        {
            _qrPhase = this.QrLogin.Phase;
            this.RaiseChanged();
        }
    }

    private void RaiseChanged() => this.Changed?.Invoke();
}
