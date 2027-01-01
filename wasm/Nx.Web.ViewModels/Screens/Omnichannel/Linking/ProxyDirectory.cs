// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;

namespace Nx.Web.ViewModels.Screens.Omnichannel.Linking;

/// <summary>
/// The organization's proxies as the channel-account screens need them: the names of assigned ones and the choices of a
/// dialog. Read only when there is something to show.
/// </summary>
public sealed class ProxyDirectory
{
    private readonly ListLoad _list = new();
    private readonly Func<IChannelAccountSocketClient?> _client;
    private readonly HashSet<Guid> _asked = [];

    /// <summary>Initializes the directory.</summary>
    public ProxyDirectory(Func<IChannelAccountSocketClient?> client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the proxies of the last successful read.</summary>
    public IReadOnlyList<EgressProxySnapshot> Items { get; private set; } = [];

    /// <summary>Gets the two letters of the server's country as of the last successful read, empty when unknown.</summary>
    public string ServerCountry { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether a read is running.</summary>
    public bool IsReading => _list.IsLoading;

    /// <summary>Gets a value indicating whether a read succeeded.</summary>
    public bool IsLoaded => _list.IsLoaded;

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey => _list.ErrorKey;

    /// <summary>
    /// Gets a value indicating whether the last read has ended with the list. Only then may a choice of proxy be acted on:
    /// before that "no proxy" may be all there is to choose.
    /// </summary>
    public bool IsRead => _list.IsLoaded && !_list.IsLoading && _list.ErrorKey is null;

    /// <summary>Returns the name of the proxy, or null when it is not in the list.</summary>
    public string? NameOf(Guid proxyId) => this.Items.FirstOrDefault(p => p.ProxyId == proxyId)?.Name;

    /// <summary>Reads the list when one of <paramref name="proxyIds"/> has no name yet and was not asked for before.</summary>
    public Task NameAsync(IEnumerable<Guid> proxyIds)
    {
        ArgumentNullException.ThrowIfNull(proxyIds);
        Guid[] unknown = [.. proxyIds.Where(id => id != Guid.Empty && this.NameOf(id) is null && !_asked.Contains(id))];
        if (unknown.Length == 0 || _client() is null)
        {
            return Task.CompletedTask;
        }

        _asked.UnionWith(unknown);
        return this.LoadAsync();
    }

    /// <summary>Reads the list.</summary>
    public async Task LoadAsync()
    {
        IChannelAccountSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        await _list.RunAsync(
            () =>
            {
                this.Changed?.Invoke();
                return client.ListEgressProxiesAsync(CancellationToken.None);
            },
            static outcome => outcome.Status,
            outcome =>
            {
                this.Items = outcome.Proxies;
                this.ServerCountry = outcome.ServerCountry;
            },
            CancellationToken.None).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>Forgets the list; a read still running is ignored.</summary>
    public void Clear()
    {
        _list.Reset();
        _asked.Clear();
        this.Items = [];
        this.ServerCountry = string.Empty;
        this.Changed?.Invoke();
    }
}
