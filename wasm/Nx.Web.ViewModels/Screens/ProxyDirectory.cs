// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The organization's proxies as the channel-account screens need them: the names of assigned ones and the choices of a
/// dialog. Read only when there is something to show.
/// </summary>
public sealed class ProxyDirectory
{
    private readonly LoadSequence _loads = new();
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

    /// <summary>Gets a value indicating whether a read succeeded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether a read is running.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the localization key of the last error, or null.</summary>
    public string? ErrorKey { get; private set; }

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

        await _loads.RunAsync(
            v => this.IsLoading = v,
            k => this.ErrorKey = k,
            async ticket =>
            {
                this.Changed?.Invoke();
                ListEgressProxiesOutcome outcome = await client.ListEgressProxiesAsync(CancellationToken.None).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (outcome.IsOk)
                {
                    this.Items = outcome.Proxies;
                    this.IsLoaded = true;
                }
                else
                {
                    this.ErrorKey = ScreenErrors.ForStatus(outcome.Status);
                }
            },
            CancellationToken.None).ConfigureAwait(false);
        this.Changed?.Invoke();
    }

    /// <summary>Forgets the list; a read still running is ignored.</summary>
    public void Clear()
    {
        _ = _loads.Begin();
        _asked.Clear();
        this.Items = [];
        this.IsLoaded = false;
        this.IsLoading = false;
        this.ErrorKey = null;
        this.Changed?.Invoke();
    }
}
