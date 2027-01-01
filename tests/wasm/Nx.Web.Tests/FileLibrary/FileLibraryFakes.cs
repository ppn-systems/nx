// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.FileLibrary;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Tests.FileLibrary;

/// <summary>library.js as the portal sees it: copies by file id, and the test says what is on screen.</summary>
internal sealed class FakeLibraryScript : ILibraryScript
{
    private readonly HashSet<Guid> _copies = [];
    private readonly Queue<TaskCompletionSource> _held = new();
    private Action<IReadOnlyList<LibrarySighting>>? _seen;
    private Action? _more;
    private int _key;

    /// <summary>Gets the id of the element watched, or null.</summary>
    public string? Watched { get; private set; }

    public List<(Guid File, string Url)> Loads { get; } = [];

    public List<(Guid File, string Url)> Opens { get; } = [];

    public List<(string Url, string Name, string Type, string Fallback)> Saves { get; } = [];

    public HashSet<int> Drawn { get; } = [];

    public int Closes { get; private set; }

    public int Clears { get; private set; }

    public Func<Guid, (LibraryPicture, long)> Answer { get; set; } = static _ => (LibraryPicture.Drawn, 1000);

    public Func<Guid, LibraryPicture> Shown { get; set; } = static _ => LibraryPicture.Drawn;

    public TransferResult Saved { get; set; } = TransferResult.Done;

    /// <summary>Gets or sets a value indicating whether a transfer of a small picture waits to be released.</summary>
    public bool Holds { get; set; }

    /// <summary>Gets or sets what the picture of the dialog waits for.</summary>
    public TaskCompletionSource? HeldOpen { get; set; }

    public Task WatchAsync(string containerId, Action<IReadOnlyList<LibrarySighting>> seen, Action more)
    {
        this.Watched = containerId;
        _seen = seen;
        _more = more;
        return Task.CompletedTask;
    }

    public Task UnwatchAsync()
    {
        this.Watched = null;
        return Task.CompletedTask;
    }

    public Task<bool> PaintAsync(int key, Guid file)
    {
        bool kept = _copies.Contains(file);
        if (kept)
        {
            _ = this.Drawn.Add(key);
        }

        return Task.FromResult(kept);
    }

    public async Task<(LibraryPicture Result, long Bytes)> LoadAsync(int key, Guid file, string url)
    {
        this.Loads.Add((file, url));
        if (this.Holds)
        {
            TaskCompletionSource held = new();
            _held.Enqueue(held);
            await held.Task.ConfigureAwait(false);
        }

        (LibraryPicture result, long bytes) = this.Answer(file);
        if (result == LibraryPicture.Drawn)
        {
            _ = _copies.Add(file);
            _ = this.Drawn.Add(key);
        }

        return (result, bytes);
    }

    /// <summary>
    /// Ends the held transfers one after another, as a browser's single thread would: each has a signal of its own and is
    /// released on a thread without a context, so that what follows it runs before the next.
    /// </summary>
    public Task ReleaseAsync()
        => Task.Run(() =>
        {
            this.Holds = false;
            while (_held.TryDequeue(out TaskCompletionSource? held))
            {
                held.SetResult();
            }
        });

    public async Task<LibraryPicture> OpenAsync(string elementId, Guid file, string url)
    {
        this.Opens.Add((file, url));
        if (this.HeldOpen is { } held)
        {
            await held.Task.ConfigureAwait(true);
        }

        return this.Shown(file);
    }

    public Task CloseAsync()
    {
        this.Closes++;
        return Task.CompletedTask;
    }

    public Task<TransferResult> SaveAsync(string url, string name, string contentType, string fallbackName)
    {
        this.Saves.Add((url, name, contentType, fallbackName));
        return Task.FromResult(this.Saved);
    }

    public Task ClearAsync()
    {
        this.Clears++;
        _copies.Clear();
        this.Drawn.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Says that the cards of these files came into view, and returns what was told.</summary>
    public LibrarySighting[] Show(params Guid[] files)
    {
        LibrarySighting[] sightings = [.. files.Select(file => new LibrarySighting(++_key, file, Shown: true))];
        _seen?.Invoke(sightings);
        return sightings;
    }

    public void Hide(params LibrarySighting[] sightings) => _seen?.Invoke([.. sightings.Select(static s => s with { Shown = false })]);

    public void ReachEnd() => _more?.Invoke();
}

/// <summary>Files of the library with invented names.</summary>
internal static class LibraryData
{
    public const string Store = "https://store.example.com";

    public static LibraryFileSnapshot File(
        LibraryPlace place = LibraryPlace.Channel,
        LibraryFileKind kind = LibraryFileKind.Picture,
        long size = 1000,
        string name = "bien-ban.png",
        string placeName = "Thông báo chung",
        string sender = "Trần Thử",
        bool isPrivate = false,
        bool mayOpen = true,
        bool groupMember = false,
        bool elsewhere = false,
        bool? inMessage = null,
        Guid id = default)
        => new(
            id == Guid.Empty ? Guid.CreateVersion7() : id,
            inMessage ?? place is LibraryPlace.Channel or LibraryPlace.Direct or LibraryPlace.Customer ? Guid.CreateVersion7() : Guid.Empty,
            place,
            kind,
            placeName,
            isPrivate,
            false,
            false,
            sender,
            false,
            groupMember,
            groupMember,
            new DateTimeOffset(2026, 3, 9, 8, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(),
            size,
            800,
            600,
            kind == LibraryFileKind.Picture ? "image/png" : "application/pdf",
            name,
            false,
            elsewhere,
            mayOpen);

    /// <summary>A link for every id asked, as the server gives one; only opening and downloading say names.</summary>
    public static LibraryLinksSnapshot Links(IReadOnlyList<Guid> ids, LibraryLinkIntent intent, string senderName = "")
        => new(OpStatus.Ok, [.. ids.Select(id => new LibraryLinkSnapshot(
            id,
            OpStatus.Ok,
            Store + "/bucket/" + id.ToString("N") + "?sig=secret",
            intent == LibraryLinkIntent.Tiles ? string.Empty : "bien-ban.png",
            intent == LibraryLinkIntent.Tiles ? string.Empty : senderName))]);

    public static LibraryPageSnapshot Page(bool hasMore, params LibraryFileSnapshot[] files) => new(OpStatus.Ok, files, hasMore);

    public static LibraryFiguresSnapshot Figures(
        IReadOnlyList<LibrarySenderSnapshot>? senders = null, IReadOnlyList<LibraryPlaceSnapshot>? places = null)
        => new(
            OpStatus.Ok,
            [new LibraryTotalSnapshot(LibraryFileKind.Picture, 3, 3000), new LibraryTotalSnapshot(LibraryFileKind.Document, 1, 500)],
            senders ?? [],
            places ?? [],
            new DateTimeOffset(2026, 3, 10, 6, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
}

internal static class LibraryServices
{
    /// <summary>Registers what the page of the file library needs, as Program.cs does.</summary>
    public static IServiceCollection AddLibrary(this IServiceCollection services, ILibraryScript script)
    {
        _ = services.AddSingleton(script);
        return services.AddSingleton(provider =>
        {
            AdminSession? admin = provider.GetService<AdminSession>();
            LibraryTileLoader tiles = new(
                script,
                () => admin?.Library,
                provider.GetService<StorageOptions>() ?? new StorageOptions(),
                provider.GetService<TimeProvider>() ?? TimeProvider.System,
                () => new PortraitContext(admin?.State == AdminState.SignedIn, admin?.IsOffline == true, admin?.MemberId ?? Guid.Empty, "server"));
            admin?.Changed += tiles.Follow;
            return tiles;
        });
    }
}
