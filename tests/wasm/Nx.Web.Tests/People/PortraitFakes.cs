// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Tests.People;

/// <summary>portraits.js as the loader sees it: copies by picture id, and the test says what is on screen.</summary>
internal sealed class FakePortraitScript : IPortraitScript
{
    private readonly Dictionary<string, Action<IReadOnlyList<PortraitSighting>>> _watching = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> _copies = [];
    private int _key;

    /// <summary>Gets the ids of the elements watched.</summary>
    public IEnumerable<string> Watched => _watching.Keys;

    /// <summary>Gets the transfers asked for, in order.</summary>
    public List<(int Key, Guid Member, Guid Picture, string Url)> Loads { get; } = [];

    /// <summary>Gets what each circle shows now.</summary>
    public Dictionary<int, (Guid Member, Guid Picture)> Drawn { get; } = [];

    public int Clears { get; private set; }

    /// <summary>Gets or sets how a transfer ends.</summary>
    public Func<Guid, (PortraitLoadResult, long)> Answer { get; set; } = static _ => (PortraitLoadResult.Drawn, 1000);

    /// <summary>Gets or sets what a transfer waits for.</summary>
    public TaskCompletionSource? Held { get; set; }

    public Task WatchAsync(string containerId, Action<IReadOnlyList<PortraitSighting>> seen)
    {
        _watching[containerId] = seen;
        return Task.CompletedTask;
    }

    public Task UnwatchAsync(string containerId)
    {
        _ = _watching.Remove(containerId);
        return Task.CompletedTask;
    }

    public Task<bool> PaintAsync(int key, Guid member, Guid picture)
    {
        bool kept = _copies.Contains(picture);
        if (kept)
        {
            this.Drawn[key] = (member, picture);
        }

        return Task.FromResult(kept);
    }

    public async Task<(PortraitLoadResult Result, long Bytes)> LoadAsync(int key, Guid member, Guid picture, string url)
    {
        this.Loads.Add((key, member, picture, url));
        if (this.Held is { } held)
        {
            await held.Task.ConfigureAwait(true);
        }

        (PortraitLoadResult result, long bytes) = this.Answer(picture);
        if (result == PortraitLoadResult.Drawn)
        {
            _ = _copies.Add(picture);
            this.Drawn[key] = (member, picture);
        }

        return (result, bytes);
    }

    public Task HideAsync(int key)
    {
        _ = this.Drawn.Remove(key);
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        this.Clears++;
        _copies.Clear();
        this.Drawn.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Says what came into view or left it inside a watched element.</summary>
    public void Report(string containerId, params PortraitSighting[] sightings) => _watching[containerId](sightings);

    /// <summary>A circle for a member, with a key of its own.</summary>
    public PortraitSighting Sighting(Guid member, Guid? picture = null, bool head = false)
        => new(++_key, member, picture, head, Shown: true);

    /// <summary>Puts every circle the page has under a watched element on screen, and returns them.</summary>
    public async Task<IReadOnlyList<PortraitSighting>> ShowAllAsync(DomRenderer page, string containerId)
    {
        IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
        DomNode container = nodes.First(n => n.Attribute("id") == containerId);
        PortraitSighting[] shown =
        [
            .. container.All().Where(static n => n.Has("data-portrait") && n.Attribute("data-member") is not null).Select(n => this.Sighting(
                Guid.Parse(n.Attribute("data-member")!),
                n.Attribute("data-picture") is not { } known ? null : known.Length == 0 ? Guid.Empty : Guid.Parse(known),
                n.Attribute("data-portrait") == "head")),
        ];
        await page.Dispatcher.InvokeAsync(() => this.Report(containerId, shown)).ConfigureAwait(true);
        return shown;
    }
}

internal static class PortraitServices
{
    /// <summary>Registers what a page with circles needs, over the session registered beside it.</summary>
    public static IServiceCollection AddPortraits(this IServiceCollection services, IPortraitScript? script = null)
        => services.AddSingleton(provider =>
        {
            AdminSession? admin = provider.GetService<AdminSession>();
            PortraitLoader portraits = new(
                script ?? new FakePortraitScript(),
                () => admin?.Members,
                () => admin?.Storage,
                provider.GetService<StorageOptions>() ?? new StorageOptions(),
                provider.GetService<TimeProvider>() ?? TimeProvider.System,
                () => new PortraitContext(admin?.State == AdminState.SignedIn, admin?.IsOffline == true, admin?.MemberId ?? Guid.Empty, "server"));
            admin?.Changed += portraits.Follow;

            return portraits;
        });
}
