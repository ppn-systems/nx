// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members.C2S;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>Who is signed in where, as far as pictures care.</summary>
/// <param name="SignedIn">Whether somebody is signed in.</param>
/// <param name="Offline">Whether the connection is lost.</param>
/// <param name="Member">The member signed in.</param>
/// <param name="Server">The server.</param>
public readonly record struct PortraitContext(bool SignedIn, bool Offline, Guid Member, string Server);

/// <summary>
/// Decides which pictures are asked for and when: only what is on screen, at most three at once, and none where the
/// server or the store refuses. It lives as long as the portal; everything it knows is in memory.
/// </summary>
public sealed class PortraitLoader : IDisposable
{
    /// <summary>How long a circle stays on screen before anything is asked for it.</summary>
    public static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(200);

    /// <summary>How long every picture request rests after the server said it came too fast.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(30);

    /// <summary>The most transfers at once.</summary>
    public const int MaxTransfers = 3;

    /// <summary>The bytes after which, since sign-in, only the head of a page still loads.</summary>
    public const long Budget = 200 * 1024 * 1024;

    private const int StoreFailuresAllowed = 3;

    private readonly IPortraitScript _script;
    private readonly Func<IMemberSocketClient?> _members;
    private readonly Func<IStorageSocketClient?> _storage;
    private readonly StorageOptions _options;
    private readonly TimeProvider _time;
    private readonly Func<PortraitContext> _context;
    private readonly ITimer _timer;

    // What is on screen, by the script's key.
    private readonly Dictionary<int, Item> _items = [];

    // Picture of a member as answered since the last load; empty for none.
    private readonly Dictionary<Guid, Guid> _ids = [];
    private readonly HashSet<Guid> _askedAgain = [];
    private readonly HashSet<Guid> _missing = [];
    private readonly HashSet<Guid> _unreadable = [];
    private readonly HashSet<Guid> _flying = [];

    private PortraitContext _last;
    private int _session;
    private int _load;
    private bool _asking;
    private bool _idsStopped;
    private bool _stopped;
    private bool _used;
    private int _storeFailures;
    private int _transfers;
    private long _bytes;
    private long? _pausedAt;

    /// <summary>Initializes the loader.</summary>
    /// <param name="script">The script that watches and draws.</param>
    /// <param name="members">The member client of the current session.</param>
    /// <param name="storage">The storage client of the current session.</param>
    /// <param name="options">The configured storage address.</param>
    /// <param name="time">Clock.</param>
    /// <param name="context">Reads who is signed in.</param>
    public PortraitLoader(
        IPortraitScript script,
        Func<IMemberSocketClient?> members,
        Func<IStorageSocketClient?> storage,
        StorageOptions options,
        TimeProvider time,
        Func<PortraitContext> context)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(context);
        _script = script;
        _members = members;
        _storage = storage;
        _options = options;
        _time = time;
        _context = context;
        _last = context();
        _timer = time.CreateTimer(_ => this.Pump(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private enum Step
    {
        New,
        Painting,
        Waiting,
        Loading,
        Done,
    }

    /// <summary>Watches the circles inside an element of the page.</summary>
    public Task WatchAsync(string containerId)
    {
        ArgumentNullException.ThrowIfNull(containerId);
        return _script.WatchAsync(containerId, seen => this.Seen(containerId, seen));
    }

    /// <summary>Forgets the circles of an element that is gone; a running transfer finishes.</summary>
    public Task UnwatchAsync(string containerId)
    {
        ArgumentNullException.ThrowIfNull(containerId);
        List<int> gone = [];
        foreach ((int key, Item item) in _items)
        {
            if (string.Equals(item.Container, containerId, StringComparison.Ordinal))
            {
                gone.Add(key);
            }
        }

        gone.ForEach(key => _items.Remove(key));
        return _script.UnwatchAsync(containerId);
    }

    /// <summary>A list or a page is read again: picture ids are read again too, and what had stopped tries again.</summary>
    public void Refresh()
    {
        _load++;
        _ids.Clear();
        _askedAgain.Clear();
        _missing.Clear();
        _idsStopped = false;
        _stopped = false;
        _asking = false;
        _storeFailures = 0;
        foreach (Item item in _items.Values)
        {
            if (item.Step is Step.Done or Step.Waiting)
            {
                item.Step = Step.New;
            }
        }

        this.Pump();
    }

    /// <summary>Follows the session: signing out, another account and another server drop everything.</summary>
    public void Follow()
    {
        PortraitContext now = _context();
        PortraitContext before = _last;
        _last = now;
        if (!now.SignedIn || now.Member != before.Member || !string.Equals(now.Server, before.Server, StringComparison.Ordinal))
        {
            this.Drop();
        }
        else if (before.Offline && !now.Offline)
        {
            this.Refresh();
        }

        this.Pump();
    }

    /// <inheritdoc />
    public void Dispose() => _timer.Dispose();

    private void Drop()
    {
        if (!_used)
        {
            return;
        }

        _used = false;
        _session++;
        _load++;
        _items.Clear();
        _ids.Clear();
        _askedAgain.Clear();
        _missing.Clear();
        _unreadable.Clear();
        _flying.Clear();
        _transfers = 0;
        _asking = false;
        _idsStopped = false;
        _stopped = false;
        _storeFailures = 0;
        _bytes = 0;
        _pausedAt = null;
        _ = _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _ = _script.ClearAsync();
    }

    private void Seen(string container, IReadOnlyList<PortraitSighting> sightings)
    {
        if (!_context().SignedIn)
        {
            return;
        }

        long now = _time.GetTimestamp();
        foreach (PortraitSighting sighting in sightings)
        {
            if (sighting.Shown && sighting.Member != Guid.Empty)
            {
                _used = true;
                _items[sighting.Key] = new Item(container, sighting.Key, sighting.Member, sighting.Picture, sighting.Head, now);
            }
            else
            {
                _ = _items.Remove(sighting.Key);
            }
        }

        this.Pump();
    }

    // Takes every step that is due, and sets the timer for the next one.
    private void Pump()
    {
        PortraitContext context = _context();
        if (!context.SignedIn)
        {
            return;
        }

        // Copies cost nothing: they are drawn at once.
        foreach (Item item in this.Current(Step.New, Step.New))
        {
            if (item.Step != Step.New || this.PictureOf(item) is not { } picture)
            {
                continue;
            }

            if (picture == Guid.Empty || _unreadable.Contains(picture) || _missing.Contains(picture))
            {
                item.Step = Step.Done;
                _ = _script.HideAsync(item.Key);
            }
            else
            {
                item.Step = Step.Painting;
                _ = this.PaintAsync(item, picture);
            }
        }

        if (context.Offline || _options.IsUnavailable || _options.Origin.Length == 0 || _stopped)
        {
            return;
        }

        if (_pausedAt is { } paused)
        {
            TimeSpan left = Pause - _time.GetElapsedTime(paused);
            if (left > TimeSpan.Zero)
            {
                _ = _timer.Change(left, Timeout.InfiniteTimeSpan);
                return;
            }

            _pausedAt = null;
        }

        TimeSpan next = Timeout.InfiniteTimeSpan;
        List<Guid> wanted = [];
        foreach (Item item in this.Current(Step.New, Step.Waiting))
        {
            if (!item.Head && _bytes >= Budget)
            {
                continue;
            }

            TimeSpan left = Dwell - _time.GetElapsedTime(item.Since);
            if (left > TimeSpan.Zero)
            {
                next = next == Timeout.InfiniteTimeSpan || left < next ? left : next;
            }
            else if (item.Step == Step.New)
            {
                if (this.PictureOf(item) is null && wanted.Count < GetMemberPictures.MaxMemberIds && !wanted.Contains(item.Member))
                {
                    wanted.Add(item.Member);
                }
            }
            else if (item.Step == Step.Waiting && _transfers < MaxTransfers && this.PictureOf(item) is { } picture && picture != Guid.Empty && !_flying.Contains(picture))
            {
                item.Step = Step.Loading;
                _ = this.LoadAsync(item, picture);
                if (_stopped || _pausedAt is not null)
                {
                    return;
                }
            }
        }

        if (wanted.Count > 0 && !_asking && !_idsStopped)
        {
            _ = this.AskAsync(wanted);
        }

        _ = _timer.Change(next, Timeout.InfiniteTimeSpan);
    }

    private Guid? PictureOf(Item item) => item.Picture ?? (_ids.TryGetValue(item.Member, out Guid known) ? known : null);

    // A copy of the list: a step taken may end at once and change what is on screen.
    private List<Item> Current(Step first, Step second)
    {
        List<Item> found = [];
        foreach (Item item in _items.Values)
        {
            if (item.Step == first || item.Step == second)
            {
                found.Add(item);
            }
        }

        return found;
    }

    private bool IsOnScreen(Item item) => _items.TryGetValue(item.Key, out Item? now) && ReferenceEquals(now, item);

    private async Task PaintAsync(Item item, Guid picture)
    {
        int session = _session;
        bool drawn = await _script.PaintAsync(item.Key, item.Member, picture).ConfigureAwait(false);
        if (session != _session || !this.IsOnScreen(item) || item.Step != Step.Painting)
        {
            return;
        }

        item.Step = drawn ? Step.Done : Step.Waiting;
        if (!drawn)
        {
            this.Pump();
        }
    }

    private async Task AskAsync(List<Guid> wanted)
    {
        if (_members() is not { } members)
        {
            return;
        }

        _asking = true;
        int load = _load;
        try
        {
            (OpStatus status, IReadOnlyDictionary<Guid, Guid> pictures) = await members.GetMemberPicturesAsync(wanted).ConfigureAwait(false);
            if (load != _load)
            {
                return;
            }

            if (status == OpStatus.Ok)
            {
                foreach (Guid member in wanted)
                {
                    _ids[member] = pictures.TryGetValue(member, out Guid picture) ? picture : Guid.Empty;
                }
            }
            else if (status == OpStatus.RateLimited)
            {
                _pausedAt = _time.GetTimestamp();
            }
            else
            {
                _idsStopped = true;
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            if (load != _load)
            {
                return;
            }

            // A server of before this request does not answer it: one try, not one per row.
            if (RateLimitPause.IsRateLimited(ex))
            {
                _pausedAt = _time.GetTimestamp();
            }
            else
            {
                _idsStopped = true;
            }
        }

        _asking = false;
        this.Pump();
    }

    private async Task LoadAsync(Item item, Guid picture)
    {
        if (_storage() is not { } storage)
        {
            item.Step = Step.Waiting;
            return;
        }

        int session = _session;
        _transfers++;
        _ = _flying.Add(picture);
        Step after = Step.Done;
        try
        {
            ObjectDownloadLinkOutcome link = await storage.RequestObjectDownloadLinkAsync(picture).ConfigureAwait(false);
            if (session != _session)
            {
                return;
            }

            if (link.Status == OpStatus.RateLimited)
            {
                _pausedAt = _time.GetTimestamp();
                after = Step.Waiting;
            }
            else if (link.Status == OpStatus.NotFound)
            {
                // The picture was replaced since its id was read: the id is read once more.
                if (item.Picture is null && _askedAgain.Add(item.Member))
                {
                    _ = _ids.Remove(item.Member);
                    after = Step.New;
                }
                else
                {
                    _ = _missing.Add(picture);
                }
            }
            else if (link.Status != OpStatus.Ok)
            {
                this.StoreFailed();
            }
            else
            {
                (PortraitLoadResult result, long bytes) = await _script.LoadAsync(item.Key, item.Member, picture, link.Url).ConfigureAwait(false);
                if (session != _session)
                {
                    return;
                }

                _bytes += bytes;
                switch (result)
                {
                    case PortraitLoadResult.Drawn:
                        _storeFailures = 0;
                        this.DrawTheSame(item, picture);
                        break;
                    case PortraitLoadResult.Unreadable:
                        _storeFailures = 0;
                        _ = _unreadable.Add(picture);
                        break;
                    case PortraitLoadResult.ForeignOrigin:
                        _stopped = true;
                        break;
                    case PortraitLoadResult.Failed:
                        this.StoreFailed();
                        break;
                    case PortraitLoadResult.Stopped:
                    default:
                        break;
                }
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            if (session != _session)
            {
                return;
            }

            if (RateLimitPause.IsRateLimited(ex))
            {
                _pausedAt = _time.GetTimestamp();
                after = Step.Waiting;
            }
            else
            {
                this.StoreFailed();
            }
        }

        _transfers--;
        _ = _flying.Remove(picture);
        if (this.IsOnScreen(item) && item.Step == Step.Loading)
        {
            item.Step = after;
        }

        this.Pump();
    }

    // Other circles that waited for the same picture, and a circle that came back meanwhile, draw the copy now.
    private void DrawTheSame(Item loaded, Guid picture)
    {
        foreach (Item item in _items.Values)
        {
            if (!ReferenceEquals(item, loaded) && item.Step == Step.Waiting && this.PictureOf(item) == picture)
            {
                item.Step = Step.New;
            }
        }
    }

    private void StoreFailed()
    {
        // A store without CORS would otherwise log an error for every row.
        if (++_storeFailures >= StoreFailuresAllowed)
        {
            _stopped = true;
        }
    }

    private sealed class Item(string container, int key, Guid member, Guid? picture, bool head, long since)
    {
        public string Container { get; } = container;

        public int Key { get; } = key;

        public Guid Member { get; } = member;

        public Guid? Picture { get; } = picture;

        public bool Head { get; } = head;

        public long Since { get; } = since;

        public Step Step { get; set; } = Step.New;
    }
}
