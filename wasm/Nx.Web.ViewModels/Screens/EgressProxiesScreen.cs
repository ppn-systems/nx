// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>How far a check asked for on this page is.</summary>
public enum ProxyCheckProgress
{
    /// <summary>No check asked for, or its result is in the list.</summary>
    None,

    /// <summary>Waiting for the result.</summary>
    Running,

    /// <summary>No result within a minute.</summary>
    NoAnswer,
}

/// <summary>State of the <c>/proxies</c> page: the list, the form, the delete question and running checks.</summary>
public sealed class EgressProxiesScreen : IDisposable
{
    /// <summary>Most proxies the server accepts for one organization.</summary>
    public const int MaxProxies = 100;

    // Growing pauses between the reads after a check, one minute in all.
    private static readonly TimeSpan[] s_pauses =
    [
        TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(25),
    ];

    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Dictionary<Guid, Watch> _watches = [];
    private readonly Func<IChannelAccountSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly TimeProvider _time;
    private IChannelAccountSocketClient? _attached;
    private bool _disposed;

    /// <summary>Initializes the screen.</summary>
    public EgressProxiesScreen(Func<IChannelAccountSocketClient?> client, Func<string, bool> can, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _can = can;
        _time = time;
    }

    /// <summary>Raised after a change that no caller is waiting for.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether the member may see and change proxies.</summary>
    public bool CanManage => _can(AdminPermissions.ChannelAccountManage);

    /// <summary>Gets the proxies.</summary>
    public IReadOnlyList<EgressProxySnapshot> Rows { get; private set; } = [];

    /// <summary>Gets a value indicating whether the server can store a user name and password.</summary>
    public bool CanStoreCredentials { get; private set; }

    /// <summary>Gets a value indicating whether the list arrived at least once.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether the list is loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last list error, or null.</summary>
    public string? ListErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether the organization holds the most proxies it may.</summary>
    public bool IsFull => this.Rows.Count >= MaxProxies;

    /// <summary>Gets a value indicating whether a command is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the open form, or null.</summary>
    public ProxyDraft? Draft { get; private set; }

    /// <summary>Gets the localization key of the last form error, or null.</summary>
    public string? EditorErrorKey { get; private set; }

    /// <summary>Gets the proxy awaiting the delete question, as the list has it now, or null.</summary>
    public EgressProxySnapshot? PendingDelete { get; private set; }

    /// <summary>Gets the localization key of the last delete error, or null.</summary>
    public string? DeleteErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last check that could not be asked for, or null.</summary>
    public string? CheckErrorKey { get; private set; }

    /// <summary>Returns the address as shown: an IPv6 host in brackets.</summary>
    public static string Address(EgressProxySnapshot proxy)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        string host = proxy.Host.Contains(':', StringComparison.Ordinal) ? "[" + proxy.Host + "]" : proxy.Host;
        return $"{host}:{proxy.Port}";
    }

    /// <summary>
    /// Returns how a check outcome is shown: the badge, its few words and, when something has to be done, the sentence
    /// that says what.
    /// </summary>
    public static (string CssModifier, string LabelKey, string? AdviceKey) Outcome(EgressProxyCheckOutcome outcome)
        => outcome switch
        {
            EgressProxyCheckOutcome.Works => ("success", "Proxy_Check_Works_Short", null),
            EgressProxyCheckOutcome.Unreachable => ("danger", "Proxy_Check_Unreachable_Short", "Proxy_Check_Unreachable"),
            EgressProxyCheckOutcome.CredentialsRefused => ("danger", "Proxy_Check_Credentials_Short", "Proxy_Check_Credentials"),
            EgressProxyCheckOutcome.AddressNotAllowed => ("danger", "Proxy_Check_Address_Short", "Proxy_Check_Address"),
            EgressProxyCheckOutcome.ProviderUnreachable => ("warning", "Proxy_Check_Provider_Short", "Proxy_Check_Provider"),
            EgressProxyCheckOutcome.None or _ => ("neutral", "Proxy_Check_None_Short", null),
        };

    /// <summary>Returns how far the check of this proxy is.</summary>
    public ProxyCheckProgress CheckOf(Guid proxyId)
        => !_watches.TryGetValue(proxyId, out Watch? watch) ? ProxyCheckProgress.None
            : watch.Timer is null ? ProxyCheckProgress.NoAnswer : ProxyCheckProgress.Running;

    /// <summary>Loads the list with one request; without the permission none is sent.</summary>
    public async Task LoadAsync()
    {
        this.SyncConnection();
        IChannelAccountSocketClient? client = _client();
        if (client is null || !this.CanManage || _disposed)
        {
            return;
        }

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ListErrorKey = k,
            async ticket =>
            {
                ListEgressProxiesOutcome outcome = await client.ListEgressProxiesAsync(CancellationToken.None).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (outcome.IsOk)
                {
                    this.Apply(outcome);
                }
                else
                {
                    this.ListErrorKey = ScreenErrors.ForStatus(outcome.Status);
                }
            },
            CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Drops a typed password when the connection the form was filled on is gone or replaced, and closes the form and
    /// the delete question of a member who lost the permission.
    /// </summary>
    public void SyncConnection()
    {
        if (!this.CanManage && (this.Draft is not null || this.PendingDelete is not null))
        {
            this.CloseEditor();
            this.CancelDelete();
        }

        IChannelAccountSocketClient? client = _client();
        if (ReferenceEquals(client, _attached))
        {
            return;
        }

        if (_attached is not null)
        {
            this.Draft?.ClearSecrets();
        }

        _attached = client;
    }

    /// <summary>Opens the form for a new proxy.</summary>
    public void OpenCreate()
    {
        if (!this.CanManage || this.IsFull)
        {
            return;
        }

        this.SyncConnection();
        this.Draft = new ProxyDraft(null, this.CanStoreCredentials);
        this.EditorErrorKey = null;
    }

    /// <summary>Opens the form for an existing proxy.</summary>
    public void OpenEdit(EgressProxySnapshot proxy)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        if (!this.CanManage)
        {
            return;
        }

        this.SyncConnection();
        this.Draft = new ProxyDraft(proxy, this.CanStoreCredentials);
        this.EditorErrorKey = null;
    }

    /// <summary>Closes the form and drops what was typed.</summary>
    public void CloseEditor()
    {
        this.Draft?.ClearSecrets();
        this.Draft = null;
        this.EditorErrorKey = null;
    }

    /// <summary>Sends the form. The password is gone from it before the reply is awaited.</summary>
    public async Task<bool> SaveAsync()
    {
        this.SyncConnection();
        IChannelAccountSocketClient? client = _client();
        ProxyDraft? draft = this.Draft;
        if (client is null || draft is null || this.IsBusy || !this.CanManage)
        {
            return false;
        }

        draft.CommitHost();
        string? problem = draft.Problem() ?? (this.NameTaken(draft) ? "Proxy_Error_NameTaken" : null);
        if (problem is not null)
        {
            this.EditorErrorKey = problem;
            return false;
        }

        EgressProxyDraft request = draft.ToRequest();
        bool sendsCredentials = request.UserName.Length > 0;
        draft.ClearSecrets();
        OpStatus refused = OpStatus.Ok;
        bool saved = await _command.RunAsync(
            async () => (await client.UpsertEgressProxyAsync(request, CancellationToken.None).ConfigureAwait(false)).Status,
            k => this.EditorErrorKey = k,
            CancellationToken.None,
            status =>
            {
                refused = status;
                return Explain(status, draft.Original is null, sendsCredentials);
            }).ConfigureAwait(false);
        if (!saved)
        {
            if (refused is OpStatus.Conflict or OpStatus.NotFound or OpStatus.Invalid)
            {
                await this.LoadAsync().ConfigureAwait(false);
                this.ShowChange(draft, refused);
            }

            return false;
        }

        // A changed address has no check result any more; an older watch would wait for nothing.
        this.Forget(request.ProxyId);
        this.Draft = null;
        await this.LoadAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Asks about deleting.</summary>
    public void RequestDelete(EgressProxySnapshot proxy)
    {
        this.PendingDelete = proxy;
        this.DeleteErrorKey = null;
    }

    /// <summary>Closes the delete question.</summary>
    public void CancelDelete() => this.PendingDelete = null;

    /// <summary>Deletes the proxy asked about; one that accounts use is never sent.</summary>
    public async Task<bool> ConfirmDeleteAsync()
    {
        IChannelAccountSocketClient? client = _client();
        EgressProxySnapshot? proxy = this.PendingDelete;
        if (client is null || proxy is null || proxy.AccountCount > 0 || this.IsBusy || !this.CanManage)
        {
            return false;
        }

        OpStatus refused = OpStatus.Ok;
        bool deleted = await _command.RunAsync(
            () => client.DeleteEgressProxyAsync(proxy.ProxyId, CancellationToken.None),
            k => this.DeleteErrorKey = k,
            CancellationToken.None,
            status =>
            {
                refused = status;
                return status == OpStatus.Conflict ? "Proxy_Error_InUse"
                    : status == OpStatus.NotFound ? "Proxy_Error_Gone"
                    : ScreenErrors.ForStatus(status);
            }).ConfigureAwait(false);
        if (deleted)
        {
            this.PendingDelete = null;
            this.Forget(proxy.ProxyId);
        }

        if (deleted || refused is OpStatus.Conflict or OpStatus.NotFound)
        {
            await this.LoadAsync().ConfigureAwait(false);
        }

        return deleted;
    }

    /// <summary>Asks for a check and reads the list again with growing pauses until its result is there.</summary>
    public async Task CheckAsync(EgressProxySnapshot proxy)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        IChannelAccountSocketClient? client = _client();
        if (client is null || this.IsBusy || !this.CanManage || this.CheckOf(proxy.ProxyId) == ProxyCheckProgress.Running)
        {
            return;
        }

        bool queued = await _command.RunAsync(
            async () =>
            {
                OpStatus status = await client.CheckEgressProxyAsync(proxy.ProxyId, CancellationToken.None).ConfigureAwait(false);

                // Conflict: a check of this proxy is already running, so its result is what to wait for.
                return status == OpStatus.Conflict ? OpStatus.Ok : status;
            },
            k => this.CheckErrorKey = k,
            CancellationToken.None).ConfigureAwait(false);
        if (!queued || _disposed)
        {
            return;
        }

        this.Forget(proxy.ProxyId);
        Watch watch = new(proxy.LastCheckedAtUnixMs);
        _watches[proxy.ProxyId] = watch;
        this.Schedule(proxy.ProxyId, watch);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        foreach (Watch watch in _watches.Values)
        {
            watch.Timer?.Dispose();
        }

        _watches.Clear();
        this.CloseEditor();
    }

    private static string Explain(OpStatus status, bool creating, bool sendsCredentials)
    {
        // The server answers Conflict for the limit on a new proxy and for a change made meanwhile on an old one.
        if (status == OpStatus.Conflict)
        {
            return creating ? "Proxy_Error_Limit" : "Proxy_Error_Changed";
        }

        return status == OpStatus.NotFound ? "Proxy_Error_Gone"
            : status == OpStatus.Unavailable && sendsCredentials ? "Proxy_Error_NoKey"
            : ScreenErrors.ForStatus(status);
    }

    // The request carries no revision, so a change made meanwhile is seen by reading the proxy again. The form then
    // starts over from what is stored now.
    private void ShowChange(ProxyDraft draft, OpStatus refused)
    {
        if (!ReferenceEquals(this.Draft, draft) || draft.Original is not { } opened
            || this.Rows.FirstOrDefault(p => p.ProxyId == opened.ProxyId) is not { } now)
        {
            return;
        }

        bool changed = (now.Name, now.Kind, now.Host, now.Port, now.HasCredentials)
            != (opened.Name, opened.Kind, opened.Host, opened.Port, opened.HasCredentials);
        if (changed || refused == OpStatus.Conflict)
        {
            this.Draft = new ProxyDraft(now, this.CanStoreCredentials);
            this.EditorErrorKey = "Proxy_Error_Changed";
        }
    }

    // The server takes two proxies of one name; the lists and pickers could not tell them apart.
    private bool NameTaken(ProxyDraft draft)
    {
        string name = draft.Name.Trim();
        return !string.Equals(name, draft.Original?.Name, StringComparison.OrdinalIgnoreCase)
            && this.Rows.Any(p => p.ProxyId != draft.Original?.ProxyId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void Apply(ListEgressProxiesOutcome outcome)
    {
        this.Rows = outcome.Proxies;
        this.CanStoreCredentials = outcome.CanStoreCredentials;
        this.IsLoaded = true;
        foreach (Guid id in _watches.Keys.ToArray())
        {
            EgressProxySnapshot? row = this.Rows.FirstOrDefault(p => p.ProxyId == id);
            if (row is null || row.LastCheckedAtUnixMs > _watches[id].Before)
            {
                this.Forget(id);
            }
        }

        if (this.PendingDelete is { } pending)
        {
            this.PendingDelete = this.Rows.FirstOrDefault(p => p.ProxyId == pending.ProxyId);
        }
    }

    private void Forget(Guid proxyId)
    {
        if (_watches.Remove(proxyId, out Watch? watch))
        {
            watch.Timer?.Dispose();
        }
    }

    private void Schedule(Guid proxyId, Watch watch)
        => watch.Timer = _time.CreateTimer(_ => _ = this.LookAsync(proxyId, watch), null, s_pauses[watch.Step], Timeout.InfiniteTimeSpan);

    private async Task LookAsync(Guid proxyId, Watch watch)
    {
        await this.LoadAsync().ConfigureAwait(false);

        // The result arrived, another check replaced this one, or the page was left.
        if (_disposed || !_watches.TryGetValue(proxyId, out Watch? current) || !ReferenceEquals(current, watch))
        {
            this.Changed?.Invoke();
            return;
        }

        watch.Timer?.Dispose();
        watch.Timer = null;
        watch.Step++;
        if (watch.Step < s_pauses.Length)
        {
            this.Schedule(proxyId, watch);
        }

        this.Changed?.Invoke();
    }

    private sealed class Watch(long before)
    {
        public long Before { get; } = before;

        public int Step { get; set; }

        public ITimer? Timer { get; set; }
    }
}
