// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
/// State of the "load older messages" strip of the active conversation. One user action is one request (plus at most
/// <see cref="LoadedRecheckAttempts"/> rechecks of stored rows after the provider reported a load); it never pages
/// by itself. Holds ids and states only, never message text.
/// </summary>
public sealed partial class ConversationHistoryViewModel : ObservableObject, IDisposable
{
    /// <summary>Messages requested per user action.</summary>
    public const int PageLimit = 50;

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
    private readonly Action<Guid, IReadOnlyList<ChatMessageItem>> _applyOlder;
    private readonly HashSet<Guid> _exhausted = [];
    private ConversationRoomItem? _room;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _cooldownCts;
    private bool _cooling;

    /// <summary>Creates the strip state; a <see langword="null"/> <paramref name="client"/> keeps it hidden.</summary>
    public ConversationHistoryViewModel(
        IConversationHistoryClient? client,
        LocalizationService loc,
        TimeProvider time,
        Func<Guid, long?> oldestSequencedSeq,
        Action<Guid, IReadOnlyList<ChatMessageItem>> applyOlder)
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
    }

    /// <summary>Gets the current state of the strip.</summary>
    [ObservableProperty]
    public partial ConversationHistoryStripState State { get; private set; }

    /// <summary>Gets a value indicating whether the strip applies to the active conversation.</summary>
    public bool IsVisible => _client is not null && _room is not null && ChannelHistoryPagingPolicy.Allows(_room);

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
        if (_client is null || room is null || !this.CanLoad)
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
                this.ApplyAndIdle(roomId, page);
            }
            else if (page.State == ConversationHistoryLoadState.Fetching)
            {
                ConversationHistoryFetchOutcome outcome = await page.Finished.ConfigureAwait(true);
                if (this.IsStale(roomId, cts))
                {
                    return;
                }

                await this.OnFetchFinishedAsync(roomId, beforeSeq, outcome, cts).ConfigureAwait(true);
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

    private async Task OnFetchFinishedAsync(Guid roomId, long beforeSeq, ConversationHistoryFetchOutcome outcome, CancellationTokenSource cts)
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
                    this.ApplyAndIdle(roomId, again);
                    return;
                }
            }
        }

        this.Finish(ConversationHistoryStripState.Failed, true);
    }

    private bool IsStale(Guid roomId, CancellationTokenSource cts)
        => cts.IsCancellationRequested || _room is null || _room.RoomId != roomId;

    private void ApplyAndIdle(Guid roomId, ConversationHistoryPage page)
    {
        _applyOlder(roomId, page.Messages);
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

    private void StartCooldown()
    {
        _cooldownCts?.Cancel();
        _cooldownCts?.Dispose();
        CancellationTokenSource cts = new();
        _cooldownCts = cts;
        _cooling = true;
        _ = this.CooldownAsync(cts);
    }

    private async Task CooldownAsync(CancellationTokenSource cts)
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
}
