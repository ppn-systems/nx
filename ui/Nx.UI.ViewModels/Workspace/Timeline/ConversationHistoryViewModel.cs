// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.State;

namespace Nx.UI.ViewModels.Workspace.Timeline;

/// <summary>What the older-history strip of the active conversation currently shows.</summary>
public enum ConversationHistoryStripState
{
    /// <summary>Ready to load; more history may exist.</summary>
    Idle,

    /// <summary>A request or a provider fetch is running.</summary>
    Loading,

    /// <summary>The provider has nothing older (remembered for this session only).</summary>
    NothingMore,

    /// <summary>The channel is rate limiting.</summary>
    Throttled,

    /// <summary>The last attempt failed.</summary>
    Failed,

    /// <summary>The channel cannot load older history right now.</summary>
    Unavailable,
}

/// <summary>
/// Takes in a page of history: every row from <paramref name="from"/> up to <paramref name="before"/>. Answers whether
/// it put a message on screen that was not there.
/// </summary>
internal delegate bool ApplyHistoryPage(Guid roomId, IReadOnlyList<ChatMessageItem> rows, long from, long before, Guid anchor);

/// <summary>
/// Loading of older messages in the active conversation, one request at a time. Where a request can only read what is
/// stored (internal rooms, and platforms that cannot be asked for history) pages load as the reader comes near them,
/// and the strip shows only a failure. A page with nothing new to show is followed by the next one, up to
/// <see cref="EmptyPageLimit"/> per action; after that the button stays until one brings a message. Where the request may make the provider fetch history, one user action is one
/// request (plus at most <see cref="LoadedRecheckAttempts"/> rechecks of stored rows after a reported load). Holds
/// ids and states only, never message text.
/// </summary>
public sealed partial class ConversationHistoryViewModel : ObservableObject, IDisposable
{
    /// <summary>Messages requested per user action.</summary>
    public const int PageLimit = 50;

    /// <summary>How many stored pages one action reads at most while none of them shows a message.</summary>
    public const int EmptyPageLimit = 5;

    /// <summary>How many times stored rows are re-read after the provider reported a load.</summary>
    public const int LoadedRecheckAttempts = 3;

    /// <summary>Wait before each stored-row recheck.</summary>
    public static readonly TimeSpan LoadedRecheckDelay = TimeSpan.FromSeconds(2);

    /// <summary>How long the action stays disabled after a throttled or failed attempt.</summary>
    public static readonly TimeSpan RetryCooldown = TimeSpan.FromSeconds(30);

    private readonly IConversationHistoryClient? _client;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly Func<Guid, long?> _oldestSequencedSeq;
    private readonly ApplyHistoryPage _applyOlder;
    private readonly Func<Guid, long, int, CancellationToken, Task<RoomHistoryPage>>? _roomHistory;
    private readonly Action<Guid>? _reachStart;
    private readonly Func<Guid, RoomLoad>? _beginLoad;
    private readonly Func<Guid, RoomCoverage?>? _coverage;
    private bool _retrying;
    private bool _stalled;
    private readonly HashSet<Guid> _exhausted = [];
    private ConversationRoomItem? _room;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _cooldownCts;
    private bool _cooling;

    internal ConversationHistoryViewModel(
        IConversationHistoryClient? client,
        LocalizationService loc,
        TimeProvider time,
        Func<Guid, long?> oldestSequencedSeq,
        ApplyHistoryPage applyOlder,
        Func<Guid, long, int, CancellationToken, Task<RoomHistoryPage>>? roomHistory = null,
        Action<Guid>? reachStart = null,
        Func<Guid, RoomLoad>? beginLoad = null,
        Func<Guid, RoomCoverage?>? coverage = null)
    {
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(oldestSequencedSeq);
        ArgumentNullException.ThrowIfNull(applyOlder);
        _client = client;
        _loc = loc;
        _time = time;
        _oldestSequencedSeq = oldestSequencedSeq;
        _applyOlder = applyOlder;
        _roomHistory = roomHistory;
        _reachStart = reachStart;
        _beginLoad = beginLoad;
        _coverage = coverage;
    }

    /// <summary>Creates the strip state of channel conversations; a <see langword="null"/> <paramref name="client"/> keeps it hidden.</summary>
    public ConversationHistoryViewModel(
        IConversationHistoryClient? client,
        LocalizationService loc,
        TimeProvider time,
        Func<Guid, long?> oldestSequencedSeq,
        Action<Guid, IReadOnlyList<ChatMessageItem>> applyOlder)
        : this(client, loc, time, oldestSequencedSeq, Adapt(applyOlder))
    {
    }

    private static ApplyHistoryPage Adapt(Action<Guid, IReadOnlyList<ChatMessageItem>> applyOlder)
    {
        ArgumentNullException.ThrowIfNull(applyOlder);
        return (roomId, rows, _, _, _) =>
        {
            applyOlder(roomId, rows);
            return true;
        };
    }

    // A request of such a conversation may make the provider fetch history, so only the button sends one (D16).
    private bool MayFetch => _room is not null && ChannelHistoryPagingPolicy.Allows(_room);

    // Pages that only read what is stored; an overseen room keeps its own audited read and asks for nothing more.
    private bool ReadsStored
        => _room is { IsOverseeReadOnly: false }
            && !this.MayFetch
            && (_room.ExternalChannel is null ? _roomHistory is not null : _client is not null);

    /// <summary>Gets the current state of the strip.</summary>
    [ObservableProperty]
    public partial ConversationHistoryStripState State { get; private set; }

    /// <summary>Gets a value indicating whether the strip applies to the active conversation.</summary>
    public bool IsVisible => (_client is not null && this.MayFetch)
        || (this.ReadsStored
            && (_stalled
                || this.State is ConversationHistoryStripState.Failed or ConversationHistoryStripState.Throttled
                || (_retrying && this.State == ConversationHistoryStripState.Loading)));

    /// <summary>Gets a value indicating whether a load is running.</summary>
    public bool IsLoading => this.State == ConversationHistoryStripState.Loading;

    /// <summary>Gets a value indicating whether the action button is shown.</summary>
    public bool ShowAction => this.IsVisible && this.State is not (ConversationHistoryStripState.Loading or ConversationHistoryStripState.NothingMore);

    /// <summary>Gets a value indicating whether the action may run now.</summary>
    public bool CanLoad => this.IsVisible && !_cooling && this.State is not (ConversationHistoryStripState.Loading or ConversationHistoryStripState.NothingMore);

    /// <summary>Gets the localized status line (empty while idle).</summary>
    public string StatusText => this.State switch
    {
        ConversationHistoryStripState.Loading => _loc.HistoryLoading,
        ConversationHistoryStripState.NothingMore => _loc.HistoryNothingMore,
        ConversationHistoryStripState.Throttled => _loc.HistoryThrottled,
        ConversationHistoryStripState.Failed => _loc.HistoryFailed,
        ConversationHistoryStripState.Unavailable => _loc.HistoryUnavailable,
        ConversationHistoryStripState.Idle => string.Empty,
        _ => string.Empty,
    };

    /// <summary>Gets the localized action label.</summary>
    public string ActionText => _loc.HistoryLoadOlder;

    /// <summary>Selects the active conversation; cancels everything running and resets the state.</summary>
    public void SetRoom(ConversationRoomItem? room)
    {
        if (room is not null && _room is not null && room.RoomId == _room.RoomId)
        {
            // Same conversation selected again: keep a running load and its cooldown.
            _room = room;
            this.RaiseDerived();
            return;
        }

        this.CancelRunning();
        _room = room;
        _cooling = false;
        _retrying = false;
        _stalled = false;
        this.State = room is not null && _exhausted.Contains(room.RoomId) ? ConversationHistoryStripState.NothingMore : ConversationHistoryStripState.Idle;
        this.RaiseDerived();
    }

    /// <summary>Raises the localized texts after a language change.</summary>
    public void RefreshLocalizedText()
    {
        this.OnPropertyChanged(nameof(this.StatusText));
        this.OnPropertyChanged(nameof(this.ActionText));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        this.CancelRunning();
    }

    [RelayCommand(CanExecute = nameof(CanLoad))]
    private async Task LoadOlderAsync()
    {
        ConversationRoomItem? room = _room;
        if (room is null || !this.CanLoad || _loadCts is not null)
        {
            return;
        }

        if (this.ReadsStored)
        {
            _retrying = this.State is ConversationHistoryStripState.Failed or ConversationHistoryStripState.Throttled;
            await this.LoadStoredAsync(room, gap: null, forward: false).ConfigureAwait(true);
            _retrying = false;
            this.RaiseDerived();
            return;
        }

        if (_client is null)
        {
            return;
        }

        Guid roomId = room.RoomId;
        long? oldest = _oldestSequencedSeq(roomId);
        if (oldest is null)
        {
            return;
        }

        long beforeSeq = oldest.Value;
        CancellationTokenSource cts = new();
        _loadCts = cts;
        using RoomLoad? load = _beginLoad?.Invoke(roomId);
        this.State = ConversationHistoryStripState.Loading;
        try
        {
            ConversationHistoryPage page = await _client.LoadOlderAsync(roomId, beforeSeq, PageLimit, cts.Token).ConfigureAwait(true);
            if (this.IsStale(roomId, cts))
            {
                return;
            }

            if (page.Status != OpStatus.Ok)
            {
                this.Finish(ConversationHistoryStripState.Failed, true);
            }
            else if (page.State == ConversationHistoryLoadState.Messages)
            {
                this.ApplyAndIdle(roomId, page, beforeSeq, load);
            }
            else if (page.State == ConversationHistoryLoadState.Fetching)
            {
                ConversationHistoryFetchOutcome outcome = await page.Finished.ConfigureAwait(true);
                if (this.IsStale(roomId, cts))
                {
                    return;
                }

                await this.OnFetchFinishedAsync(roomId, beforeSeq, outcome, load, cts).ConfigureAwait(true);
            }
            else if (page.State == ConversationHistoryLoadState.Throttled)
            {
                this.Finish(ConversationHistoryStripState.Throttled, true);
            }
            else
            {
                this.Finish(ConversationHistoryStripState.Unavailable, false);
            }
        }
        catch (OperationCanceledException)
        {
            // Room change or dispose; the new state was already set.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!this.IsStale(roomId, cts))
            {
                this.Finish(ConversationHistoryStripState.Failed, true);
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                _loadCts = null;
            }

            cts.Dispose();
        }
    }

    /// <summary>
    /// The reader came near the oldest held message: loads one page where that only reads what is stored. After a
    /// failure only the button tries again.
    /// </summary>
    public Task LoadNearTopAsync()
        => _room is { } room
            && this.ReadsStored
            && this.State == ConversationHistoryStripState.Idle
            && !_stalled
            && !_cooling
            && _loadCts is null
            && _coverage?.Invoke(room.RoomId)?.ReachedStart != true
                ? this.LoadStoredAsync(room, gap: null, forward: false)
                : Task.CompletedTask;

    /// <summary>
    /// Loads one page of the messages missing at <paramref name="entry"/>: the oldest of them when the reader goes
    /// <paramref name="forward"/>, else the newest.
    /// </summary>
    public Task LoadGapAsync(HistoryGapEntryViewModel entry, bool forward)
        => _room is { IsOverseeReadOnly: false, ExternalChannel: null } room && _roomHistory is not null && !_cooling && _loadCts is null
            ? this.LoadStoredAsync(room, entry, forward)
            : Task.CompletedTask;

    private async Task LoadStoredAsync(ConversationRoomItem room, HistoryGapEntryViewModel? gap, bool forward)
    {
        Guid roomId = room.RoomId;
        if (gap is null ? _oldestSequencedSeq(roomId) is null : this.FindGap(roomId, gap) is null)
        {
            return;
        }

        // An internal room starts at sequence one: nothing is below it.
        if (gap is null && room.ExternalChannel is null && this.OlderThan(roomId) <= 1)
        {
            _stalled = false;
            _reachStart?.Invoke(roomId);
            this.RaiseDerived();
            return;
        }

        CancellationTokenSource cts = new();
        _loadCts = cts;
        ConversationHistoryStripState before = this.State;
        if (gap is null)
        {
            this.State = ConversationHistoryStripState.Loading;
        }
        else
        {
            (gap.IsLoading, gap.HasFailed) = (true, false);
        }

        StoredStep step = StoredStep.Nothing;
        try
        {
            // A page can hold nothing to show (rows gone, or held already): then the reader has no way to ask for
            // the next one by scrolling, so it is read at once, a few times at most.
            for (int i = 0; i < EmptyPageLimit && step == StoredStep.Nothing; i++)
            {
                step = await this.ReadStoredPageAsync(room, gap, forward, cts).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            // Room change or dispose; the new state was already set.
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            step = StoredStep.Failed;
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                _loadCts = null;
            }

            cts.Dispose();
            gap?.IsLoading = false;
        }

        if (step == StoredStep.Stale || _room?.RoomId != roomId)
        {
            return;
        }

        bool failed = step is StoredStep.Failed or StoredStep.Throttled;
        if (gap is null)
        {
            // Nothing to show after all those pages: the button stays, and only it goes on.
            _stalled = step == StoredStep.Nothing;
            this.Finish(
                step switch
                {
                    StoredStep.Failed => ConversationHistoryStripState.Failed,
                    StoredStep.Throttled => ConversationHistoryStripState.Throttled,
                    StoredStep.Done or StoredStep.Nothing or StoredStep.Stale or _ => ConversationHistoryStripState.Idle,
                },
                failed);
        }
        else if (failed)
        {
            gap.HasFailed = true;
            gap.IsCooling = true;
            this.StartCooldown(gap);
        }
        else
        {
            this.State = before;
        }
    }

    private SeqGap? FindGap(Guid roomId, HistoryGapEntryViewModel gap)
        => _coverage?.Invoke(roomId)?.Gaps.FirstOrDefault(g => g.Id == gap.GapId);

    // The next older page ends below the oldest held row, or lower, where the pages before showed nothing.
    private long OlderThan(Guid roomId)
        => Math.Min(_oldestSequencedSeq(roomId) ?? long.MaxValue, _coverage?.Invoke(roomId)?.LowestCovered ?? long.MaxValue);

    private async Task<StoredStep> ReadStoredPageAsync(
        ConversationRoomItem room, HistoryGapEntryViewModel? gap, bool forward, CancellationTokenSource cts)
    {
        Guid roomId = room.RoomId;
        long low = 0;
        long high;
        if (gap is null)
        {
            high = this.OlderThan(roomId);
            if (room.ExternalChannel is null && high <= 1)
            {
                _reachStart?.Invoke(roomId);
                return StoredStep.Done;
            }
        }
        else if (this.FindGap(roomId, gap) is { } missing)
        {
            (low, high) = (missing.Low, missing.High);
        }
        else
        {
            return StoredStep.Done;
        }

        using RoomLoad? load = _beginLoad?.Invoke(roomId);
        if (room.ExternalChannel is null)
        {
            // Going forward, a page ending this far above what is held reaches down to it: a page of so many rows
            // cannot fit in the sequences between.
            long ask = gap is not null && forward ? Math.Min(low + PageLimit, high) : high;
            RoomHistoryPage page = await _roomHistory!(roomId, ask, PageLimit, cts.Token).ConfigureAwait(true);
            if (this.IsStale(roomId, cts))
            {
                return StoredStep.Stale;
            }

            if (page.Status != OpStatus.Ok)
            {
                return page.Status == OpStatus.RateLimited ? StoredStep.Throttled : StoredStep.Failed;
            }

            // A page whose rows are all gone (cleared, expired) still covers as many sequences as it asked for.
            long from = !page.HasMore ? long.MinValue
                : page.Messages.Count > 0 ? page.Messages.Min(static m => m.RoomSeq)
                : ask - PageLimit;
            Guid anchor = gap is null ? Guid.Empty : forward ? gap.MessageAbove : gap.MessageBelow;
            bool shown = _applyOlder(roomId, load?.Filter(page.Messages) ?? page.Messages, from, ask, anchor);
            bool ended = gap is null ? !page.HasMore : this.FindGap(roomId, gap) is null;
            return shown || ended ? StoredStep.Done : StoredStep.Nothing;
        }

        ConversationHistoryPage stored = await _client!.LoadOlderAsync(roomId, high, PageLimit, cts.Token).ConfigureAwait(true);
        if (this.IsStale(roomId, cts))
        {
            return StoredStep.Stale;
        }

        if (stored.Status == OpStatus.RateLimited || (stored.Status == OpStatus.Ok && stored.State == ConversationHistoryLoadState.Throttled))
        {
            return StoredStep.Throttled;
        }

        if (stored.Status != OpStatus.Ok)
        {
            return StoredStep.Failed;
        }

        if (stored.State != ConversationHistoryLoadState.Messages || stored.Messages.Count == 0)
        {
            // Nothing older is stored and this platform cannot be asked: this is the start.
            _reachStart?.Invoke(roomId);
            return StoredStep.Done;
        }

        return _applyOlder(roomId, load?.Filter(stored.Messages) ?? stored.Messages, stored.Messages.Min(static m => m.RoomSeq), high, Guid.Empty)
            ? StoredStep.Done
            : StoredStep.Nothing;
    }

    private async Task OnFetchFinishedAsync(Guid roomId, long beforeSeq, ConversationHistoryFetchOutcome outcome, RoomLoad? load, CancellationTokenSource cts)
    {
        if (outcome == ConversationHistoryFetchOutcome.Exhausted)
        {
            _ = _exhausted.Add(roomId);
            this.Finish(ConversationHistoryStripState.NothingMore, false);
            return;
        }

        if (outcome == ConversationHistoryFetchOutcome.Throttled)
        {
            this.Finish(ConversationHistoryStripState.Throttled, true);
            return;
        }

        if (outcome == ConversationHistoryFetchOutcome.Loaded && _client is not null)
        {
            // The connector enqueued rows; the inbound worker may not have stored them yet, so re-read a bounded number of times.
            for (int attempt = 0; attempt < LoadedRecheckAttempts; attempt++)
            {
                await Task.Delay(LoadedRecheckDelay, _time, cts.Token).ConfigureAwait(true);
                ConversationHistoryPage again = await _client.LoadOlderAsync(roomId, beforeSeq, PageLimit, cts.Token).ConfigureAwait(true);
                if (this.IsStale(roomId, cts))
                {
                    return;
                }

                if (again.Status == OpStatus.Ok && again.State == ConversationHistoryLoadState.Messages)
                {
                    this.ApplyAndIdle(roomId, again, beforeSeq, load);
                    return;
                }
            }
        }

        this.Finish(ConversationHistoryStripState.Failed, true);
    }

    private bool IsStale(Guid roomId, CancellationTokenSource cts)
        => cts.IsCancellationRequested || _room is null || _room.RoomId != roomId;

    private void ApplyAndIdle(Guid roomId, ConversationHistoryPage page, long beforeSeq, RoomLoad? load)
    {
        if (page.Messages.Count > 0)
        {
            _ = _applyOlder(roomId, load?.Filter(page.Messages) ?? page.Messages, page.Messages.Min(static m => m.RoomSeq), beforeSeq, Guid.Empty);
        }

        this.Finish(ConversationHistoryStripState.Idle, false);
    }

    private void Finish(ConversationHistoryStripState state, bool cooldown)
    {
        this.State = state;
        if (cooldown)
        {
            this.StartCooldown();
        }

        this.RaiseDerived();
    }

    private void StartCooldown(HistoryGapEntryViewModel? gap = null)
    {
        _cooldownCts?.Cancel();
        _cooldownCts?.Dispose();
        CancellationTokenSource cts = new();
        _cooldownCts = cts;
        _cooling = true;
        _ = this.CooldownAsync(cts, gap);
    }

    private async Task CooldownAsync(CancellationTokenSource cts, HistoryGapEntryViewModel? gap)
    {
        try
        {
            await Task.Delay(RetryCooldown, _time, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ReferenceEquals(_cooldownCts, cts))
        {
            _cooling = false;
            gap?.IsCooling = false;
            this.RaiseDerived();
        }
    }

    private void CancelRunning()
    {
        _loadCts?.Cancel();
        _loadCts = null;
        _cooldownCts?.Cancel();
        _cooldownCts?.Dispose();
        _cooldownCts = null;
    }

    partial void OnStateChanged(ConversationHistoryStripState value) => this.RaiseDerived();

    private void RaiseDerived()
    {
        this.OnPropertyChanged(nameof(this.IsVisible));
        this.OnPropertyChanged(nameof(this.IsLoading));
        this.OnPropertyChanged(nameof(this.ShowAction));
        this.OnPropertyChanged(nameof(this.CanLoad));
        this.OnPropertyChanged(nameof(this.StatusText));
        this.LoadOlderCommand.NotifyCanExecuteChanged();
    }

    private enum StoredStep
    {
        /// <summary>A message came into view, or there is nothing more to read.</summary>
        Done,

        /// <summary>The page showed nothing new, and more may follow.</summary>
        Nothing,

        Failed,

        Throttled,

        /// <summary>The reader is elsewhere.</summary>
        Stale,
    }
}
