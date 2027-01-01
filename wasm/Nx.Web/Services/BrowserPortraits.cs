// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;

namespace Nx.Web.Services;

/// <summary>Watches and draws the circles through <c>wwwroot/js/portraits.js</c>.</summary>
internal sealed class BrowserPortraits : IPortraitScript, IDisposable
{
    private readonly IJSRuntime _js;
    private readonly StorageOptions _options;
    private readonly Dictionary<string, DotNetObjectReference<Listener>> _listeners = new(StringComparer.Ordinal);

    public BrowserPortraits(IJSRuntime js, StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(js);
        ArgumentNullException.ThrowIfNull(options);
        _js = js;
        _options = options;
    }

    public Task WatchAsync(string containerId, Action<IReadOnlyList<PortraitSighting>> seen)
    {
        this.Release(containerId);
        DotNetObjectReference<Listener> listener = DotNetObjectReference.Create(new Listener(seen));
        _listeners[containerId] = listener;
        return _js.InvokeVoidAsync("nxPortraits.watch", containerId, listener).AsTask();
    }

    public async Task UnwatchAsync(string containerId)
    {
        await _js.InvokeVoidAsync("nxPortraits.unwatch", containerId).ConfigureAwait(false);
        this.Release(containerId);
    }

    public async Task<bool> PaintAsync(int key, Guid member, Guid picture)
        => await _js.InvokeAsync<bool>("nxPortraits.paint", key, member, picture).ConfigureAwait(false);

    public async Task<(PortraitLoadResult Result, long Bytes)> LoadAsync(int key, Guid member, Guid picture, string url)
    {
        string[] answer = await _js.InvokeAsync<string[]>("nxPortraits.load", key, member, picture, url, _options.Origin).ConfigureAwait(false);
        PortraitLoadResult result = answer[0] switch
        {
            "ok" => PortraitLoadResult.Drawn,
            "unreadable" or "too-large" => PortraitLoadResult.Unreadable,
            "foreign" => PortraitLoadResult.ForeignOrigin,
            "stopped" => PortraitLoadResult.Stopped,
            _ => PortraitLoadResult.Failed,
        };
        return (result, long.Parse(answer[1], CultureInfo.InvariantCulture));
    }

    public Task HideAsync(int key) => _js.InvokeVoidAsync("nxPortraits.hide", key).AsTask();

    public Task ClearAsync() => _js.InvokeVoidAsync("nxPortraits.clear").AsTask();

    public void Dispose()
    {
        foreach (DotNetObjectReference<Listener> listener in _listeners.Values)
        {
            listener.Dispose();
        }

        _listeners.Clear();
    }

    private void Release(string containerId)
    {
        if (_listeners.Remove(containerId, out DotNetObjectReference<Listener>? listener))
        {
            listener.Dispose();
        }
    }

    /// <summary>What the script calls when circles come into view or leave it.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]
    internal sealed class Listener
    {
        private readonly Action<IReadOnlyList<PortraitSighting>> _seen;

        public Listener(Action<IReadOnlyList<PortraitSighting>> seen) => _seen = seen;

        // [key, member, picture or "?", "1" for a head, "1" for on screen] each.
        [JSInvokable]
        public void OnPortraits(string[][] rows)
        {
            List<PortraitSighting> sightings = [];
            foreach (string[] row in rows)
            {
                Guid? picture = row[2] == "?" ? null : Guid.TryParse(row[2], out Guid known) ? known : Guid.Empty;
                sightings.Add(new PortraitSighting(
                    int.Parse(row[0], CultureInfo.InvariantCulture),
                    Guid.TryParse(row[1], out Guid member) ? member : Guid.Empty,
                    picture,
                    row[3] == "1",
                    row[4] == "1"));
            }

            _seen(sightings);
        }
    }
}
