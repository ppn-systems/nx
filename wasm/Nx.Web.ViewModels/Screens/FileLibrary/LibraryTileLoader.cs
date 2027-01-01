// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens.Crm.CustomerBook;
using Nx.Web.ViewModels.Screens.People;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

/// <summary>
/// Decides which small pictures of the file library are asked for and when: only for cards on screen that may load by
/// themselves, their links in packets, three transfers at once. Every link is a link to the original and is recorded, so
/// it is used once and kept nowhere. It lives as long as the portal, for the budget of a sign-in; all in memory.
/// </summary>
public sealed class LibraryTileLoader : IDisposable
{
    /// <summary>How long a card stays on screen before anything is asked for it.</summary>
    public static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(200);

    /// <summary>The least time between two link requests, within the server's two a second.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(500);

    /// <summary>How long every request rests after the server said it came too fast.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(30);

    /// <summary>How long a link that was not ready in time waits for its one other try.</summary>
    public static readonly TimeSpan Retry = TimeSpan.FromSeconds(5);

    /// <summary>The most links of one request.</summary>
    public const int MaxLinks = 12;

    /// <summary>The most transfers at once.</summary>
    public const int MaxTransfers = 3;

    /// <summary>The bytes after which, since sign-in, a press is asked for.</summary>
    public const long Budget = 200 * 1024 * 1024;

    private const int StoreFailuresAllowed = 3;

    private readonly ILibraryScript _script;
    private readonly Func<IFileLibrarySocketClient?> _client;
    private readonly StorageOptions _options;
    private readonly TimeProvider _time;
    private readonly Func<PortraitContext> _context;
    private readonly ITimer _timer;

    // What is on screen, by the script's key.
    private readonly Dictionary<int, Item> _items = [];
    private readonly Queue<(Guid File, string Url)> _links = new();
    private readonly HashSet<Guid> _retried = [];

    // Files that are not asked again: refused, unreadable or gone.
    private readonly HashSet<Guid> _given = [];

    private PortraitContext _last;
    private Func<Guid, bool> _may = static _ => false;
    private int _session;
    private bool _asking;
    private int _transfers;
    private int _storeFailures;
    private long _bytes;
    private long _budget = Budget;
    private long? _askedAt;
    private long? _pausedAt;

    /// <summary>Initializes the loader.</summary>
    /// <param name="script">The script that watches and draws.</param>
    /// <param name="client">The library client of the current session.</param>
    /// <param name="options">The configured storage address.</param>
    /// <param name="time">Clock.</param>
    /// <param name="context">Reads who is signed in.</param>
    public LibraryTileLoader(
        ILibraryScript script,
        Func<IFileLibrarySocketClient?> client,
        StorageOptions options,
        TimeProvider time,
        Func<PortraitContext> context)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(context);
        _script = script;
        _client = client;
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

    /// <summary>Raised when one of the three states below changes.</summary>
    public event Action? Changed;

    /// <summary>Raised when the server says that the right is gone.</summary>
    public event Action? Refused;

    /// <summary>Gets a value indicating whether the server said that the hour's limit of files is reached.</summary>
    public bool IsLimitReached { get; private set; }

    /// <summary>Gets a value indicating whether the bytes of this sign-in are used up until a press.</summary>
    public bool IsBudgetReached { get; private set; }

    /// <summary>Gets a value indicating whether the storage failed so often that nothing more is tried.</summary>
    public bool IsStoreFailing { get; private set; }

    /// <summary>Watches the cards inside an element of the page; <paramref name="may"/> says which files load by themselves.</summary>
    public Task WatchAsync(string containerId, Func<Guid, bool> may, Action more)
    {
        ArgumentNullException.ThrowIfNull(containerId);
        ArgumentNullException.ThrowIfNull(may);
        ArgumentNullException.ThrowIfNull(more);
        _may = may;
        int session = _session;
        return _script.WatchAsync(
            containerId,
            seen =>
            {
                if (session == _session)
                {
                    this.Seen(seen);
                }
            },
            () =>
            {
                if (session == _session)
                {
                    more();
                }
            });
    }

    /// <summary>The list is read again: what had stopped tries again.</summary>
    public void Refresh()
    {
        _retried.Clear();
        _given.Clear();
        _storeFailures = 0;
        this.IsStoreFailing = false;
        this.IsLimitReached = false;
        foreach (Item item in _items.Values.Where(static i => i.Step == Step.Done && !i.IsDrawn))
        {
            item.Step = Step.Waiting;
            item.RetryAt = null;
        }

        this.Changed?.Invoke();
        this.Pump();
    }

    /// <summary>A press: what had stopped goes on, with another amount of bytes.</summary>
    public void Continue()
    {
        _budget = _bytes + Budget;
        this.IsBudgetReached = false;
        this.Refresh();
    }

    /// <summary>The page is left or the right is gone: cards, links, copies and transfers go.</summary>
    public void Leave()
    {
        _session++;
        _may = static _ => false;
        _items.Clear();
        _links.Clear();
        _retried.Clear();
        _given.Clear();
        _transfers = 0;
        _storeFailures = 0;
        _asking = false;
        this.IsStoreFailing = false;
        this.IsBudgetReached = false;
        _ = _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _ = _script.UnwatchAsync();
        _ = _script.ClearAsync();
    }

    /// <summary>Follows the session: signing out, another account and another server start from nothing.</summary>
    public void Follow()
    {
        PortraitContext now = _context();
        PortraitContext before = _last;
        _last = now;
        if (!now.SignedIn || now.Member != before.Member || !string.Equals(now.Server, before.Server, StringComparison.Ordinal))
        {
            if (before.SignedIn)
            {
                this.Leave();
                _bytes = 0;
                _budget = Budget;
                _askedAt = null;
                _pausedAt = null;
                this.IsLimitReached = false;
            }
        }
        else
        {
            this.Pump();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _timer.Dispose();

    private void Seen(IReadOnlyList<LibrarySighting> sightings)
    {
        long now = _time.GetTimestamp();
        foreach (LibrarySighting sighting in sightings)
        {
            if (sighting.Shown && sighting.File != Guid.Empty)
            {
                _items[sighting.Key] = new Item(sighting.Key, sighting.File, now);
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
        foreach (Item item in _items.Values.Where(static i => i.Step == Step.New).ToList())
        {
            if (item.Step == Step.New && _may(item.File))
            {
                item.Step = Step.Painting;
                _ = this.PaintAsync(item);
            }
        }

        if (context.Offline || _options.IsUnavailable || _options.Origin.Length == 0 || this.IsStoreFailing)
        {
            return;
        }

        while (_transfers < MaxTransfers && _links.TryDequeue(out (Guid File, string Url) link))
        {
            // Whose card has left the screen is not fetched: the link is dropped.
            if (_items.Values.FirstOrDefault(i => i.File == link.File && i.Step == Step.Loading) is { } item)
            {
                _ = this.LoadAsync(item, link.Url);
                if (this.IsStoreFailing)
                {
                    return;
                }
            }
        }

        this.Ask();
    }

    private void Ask()
    {
        if (_asking || _links.Count > 0 || this.IsLimitReached || this.IsBudgetReached)
        {
            return;
        }

        List<Item> due = [];
        HashSet<Guid> files = [];
        TimeSpan next = Timeout.InfiniteTimeSpan;
        foreach (Item item in _items.Values)
        {
            if (item.Step != Step.Waiting || !_may(item.File) || _given.Contains(item.File))
            {
                continue;
            }

            TimeSpan left = Max(Dwell - _time.GetElapsedTime(item.Since), item.RetryAt is { } at ? at - _time.GetUtcNow() : TimeSpan.Zero);
            if (left > TimeSpan.Zero)
            {
                next = next == Timeout.InfiniteTimeSpan || left < next ? left : next;
            }
            else if (files.Count < MaxLinks && files.Add(item.File))
            {
                due.Add(item);
            }
        }

        if (due.Count > 0)
        {
            TimeSpan rest = Max(
                _askedAt is { } asked ? Gap - _time.GetElapsedTime(asked) : TimeSpan.Zero,
                _pausedAt is { } paused ? Pause - _time.GetElapsedTime(paused) : TimeSpan.Zero);
            if (rest > TimeSpan.Zero)
            {
                next = rest;
            }
            else if (_bytes >= _budget)
            {
                this.IsBudgetReached = true;
                this.Changed?.Invoke();
            }
            else
            {
                _ = this.LinksAsync(due);
                return;
            }
        }

        _ = _timer.Change(next, Timeout.InfiniteTimeSpan);
    }

    private async Task PaintAsync(Item item)
    {
        int session = _session;
        bool drawn = await _script.PaintAsync(item.Key, item.File).ConfigureAwait(false);
        if (session != _session || item.Step != Step.Painting)
        {
            return;
        }

        item.IsDrawn = drawn;
        item.Step = drawn ? Step.Done : Step.Waiting;
        if (!drawn)
        {
            this.Pump();
        }
    }

    private async Task LinksAsync(List<Item> due)
    {
        if (_client() is not { } client)
        {
            return;
        }

        int session = _session;
        _asking = true;
        _askedAt = _time.GetTimestamp();
        foreach (Item item in due)
        {
            item.Step = Step.Loading;
        }

        try
        {
            LibraryLinksSnapshot reply = await client.GetLinksAsync([.. due.Select(static i => i.File)], LibraryLinkIntent.Tiles).ConfigureAwait(false);
            if (session != _session)
            {
                return;
            }

            if (reply.Status == OpStatus.Ok)
            {
                Dictionary<Guid, LibraryLinkSnapshot> answers = [];
                foreach (LibraryLinkSnapshot answer in reply.Links)
                {
                    answers[answer.ObjectId] = answer;
                }

                foreach (Item item in due)
                {
                    this.Take(item, answers.GetValueOrDefault(item.File));
                }
            }
            else if (reply.Status == OpStatus.Forbidden)
            {
                _asking = false;
                this.Leave();
                this.Refused?.Invoke();
                return;
            }
            else
            {
                if (reply.Status == OpStatus.RateLimited)
                {
                    this.Rest(due);
                }
                else
                {
                    due.ForEach(this.Later);
                }
            }
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            if (session != _session)
            {
                return;
            }

            if (ScreenErrors.IsForbidden(ex))
            {
                _asking = false;
                this.Leave();
                this.Refused?.Invoke();
                return;
            }

            if (RateLimitPause.IsRateLimited(ex))
            {
                this.Rest(due);
            }
            else
            {
                due.ForEach(this.Later);
                this.StoreFailed();
            }
        }

        _asking = false;
        this.Pump();
    }

    private void Take(Item item, LibraryLinkSnapshot? answer)
    {
        switch (answer?.Status)
        {
            case OpStatus.Ok:
                _links.Enqueue((item.File, answer.Url));
                break;
            case OpStatus.RateLimited:
                item.Step = Step.Waiting;
                if (!this.IsLimitReached)
                {
                    this.IsLimitReached = true;
                    this.Changed?.Invoke();
                }

                break;
            case OpStatus.Unavailable:
                this.Later(item);
                break;
            case OpStatus.Unauthorized:
            case OpStatus.Forbidden:
            case OpStatus.NotFound:
            case OpStatus.Invalid:
            case OpStatus.Conflict:
            case OpStatus.Fault:
            case OpStatus.Stale:
            case null:
            default:
                item.Step = Step.Done;
                _ = _given.Add(item.File);
                break;
        }
    }

    // One other try, later; after that the card keeps its mark.
    private void Later(Item item)
    {
        if (_retried.Add(item.File))
        {
            item.Step = Step.Waiting;
            item.RetryAt = _time.GetUtcNow() + Retry;
        }
        else
        {
            item.Step = Step.Done;
            _ = _given.Add(item.File);
        }
    }

    private void Rest(List<Item> due)
    {
        _pausedAt = _time.GetTimestamp();
        due.ForEach(static item => item.Step = Step.Waiting);
    }

    private async Task LoadAsync(Item item, string url)
    {
        int session = _session;
        _transfers++;
        (LibraryPicture result, long bytes) = await _script.LoadAsync(item.Key, item.File, url).ConfigureAwait(false);
        if (session != _session)
        {
            return;
        }

        _transfers--;
        _bytes += bytes;
        item.Step = Step.Done;
        switch (result)
        {
            case LibraryPicture.Drawn:
                item.IsDrawn = true;
                _storeFailures = 0;
                break;
            case LibraryPicture.Unreadable:
                _storeFailures = 0;
                _ = _given.Add(item.File);
                break;
            case LibraryPicture.ForeignOrigin:
                this.IsStoreFailing = true;
                this.Changed?.Invoke();
                break;
            case LibraryPicture.Failed:
                this.StoreFailed();
                break;
            case LibraryPicture.Stopped:
            default:
                break;
        }

        this.Pump();
    }

    private void StoreFailed()
    {
        // A store without CORS would otherwise log an error for every card.
        if (++_storeFailures >= StoreFailuresAllowed && !this.IsStoreFailing)
        {
            this.IsStoreFailing = true;
            this.Changed?.Invoke();
        }
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private sealed class Item(int key, Guid file, long since)
    {
        public int Key { get; } = key;

        public Guid File { get; } = file;

        public long Since { get; } = since;

        public DateTimeOffset? RetryAt { get; set; }

        public Step Step { get; set; } = Step.New;

        public bool IsDrawn { get; set; }
    }
}
