// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Message search of the details drawer: explicit (Enter / button) search, keyset paging and jump-to-message.</summary>
public sealed partial class RoomInChatSearchViewModel : ObservableObject
{
    /// <summary>Hits requested per page.</summary>
    public const int PageSize = 30;

    /// <summary>Minimum trimmed query length that triggers a search.</summary>
    public const int MinQueryLength = 2;

    /// <summary>Maximum query length sent to the server (mirrors the server cap).</summary>
    public const int MaxQueryLength = 200;

    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly MessageJumpCoordinator _jump;
    private CancellationTokenSource? _inFlight;
    private string _lastQuery = string.Empty;
    private Guid _lastRoomId;

    /// <summary>Creates the search over the active-room context.</summary>
    public RoomInChatSearchViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        MessageJumpCoordinator jump)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(jump);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        _jump = jump;
    }

    /// <summary>Raised when the shown hits changed.</summary>
    internal event Action? ResultsChanged;

    /// <summary>When the next shown hit ends; <see langword="null"/> when none can.</summary>
    internal DateTimeOffset? NextEnd => this.Results.Min(static hit => hit.ExpiresAtUtc);

    // Messages that ended: by id, or by the end their own hit carries, held in the timeline or not.
    internal void Remove(IReadOnlySet<Guid> ended)
    {
        DateTimeOffset now = _time.GetUtcNow();
        bool removed = false;
        for (int i = this.Results.Count - 1; i >= 0; i--)
        {
            if (ended.Contains(this.Results[i].MessageId) || this.Results[i].ExpiresAtUtc <= now)
            {
                this.Results.RemoveAt(i);
                removed = true;
            }
        }

        if (!removed)
        {
            return;
        }

        if (this.Results.Count == 0)
        {
            this.CanLoadMore = false;
            this.HasNoResults = true;
        }

        this.ResultsChanged?.Invoke();
    }

    /// <summary>Search hits returned inside the <c>Search in chat</c> sub-pane.</summary>
    public ObservableRangeList<RoomSearchHitViewModel> Results { get; } = [];

    /// <summary>In-chat search keyword.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>True while a search or a page load is running.</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; set; }

    /// <summary>True when the last page was full, so another page may exist.</summary>
    [ObservableProperty]
    public partial bool CanLoadMore { get; set; }

    /// <summary>True only after a completed search that returned no hits.</summary>
    [ObservableProperty]
    public partial bool HasNoResults { get; set; }

    /// <summary>Inline notice shown when a hit could not be opened (for example, it expired since the search).</summary>
    [ObservableProperty]
    public partial string Notice { get; set; } = string.Empty;

    /// <summary>True when the hint about the minimum query length should be shown.</summary>
    public bool ShowMinLengthHint => !this.IsSearching && !this.HasNoResults && this.Results.Count == 0;

    /// <summary>Clears the results and the keyword and cancels any in-flight search.</summary>
    public void Reset()
    {
        this.CancelInFlight();
        this.ClearResults();
        this.Query = string.Empty;
    }

    partial void OnIsSearchingChanged(bool value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.ShowMinLengthHint));
    }

    partial void OnHasNoResultsChanged(bool value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.ShowMinLengthHint));
    }

    /// <summary>Searches for <see cref="Query"/> in the active room, replacing the results.</summary>
    [RelayCommand]
    private async Task ExecuteAsync()
    {
        string query = NormalizeQuery(this.Query);
        this.Notice = string.Empty;
        if (query.Length < MinQueryLength)
        {
            this.CancelInFlight();
            this.ClearResults();
            return;
        }

        Guid roomId = _room.ActiveRoomId;
        if (roomId == Guid.Empty)
        {
            return;
        }

        _lastQuery = query;
        _lastRoomId = roomId;
        await this.RunAsync(roomId, query, before: null, append: false).ConfigureAwait(true);
    }

    /// <summary>Loads the next page after the last hit.</summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!this.CanLoadMore || this.IsSearching || this.Results.Count == 0)
        {
            return;
        }

        RoomSearchHitViewModel last = this.Results[^1];
        await this.RunAsync(_lastRoomId, _lastQuery, new MessageSearchCursor(last.CreatedAtUtc, last.MessageId), append: true).ConfigureAwait(true);
    }

    private static string NormalizeQuery(string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        return trimmed.Length > MaxQueryLength ? trimmed[..MaxQueryLength] : trimmed;
    }

    private async Task RunAsync(Guid roomId, string query, MessageSearchCursor? before, bool append)
    {
        this.CancelInFlight();
        CancellationTokenSource cts = new();
        _inFlight = cts;
        this.IsSearching = true;
        try
        {
            IReadOnlyList<ChatMessageItem> hits = await _session
                .SearchRoomMessagesAsync(roomId, query, null, null, null, PageSize, before, cts.Token)
                .ConfigureAwait(true);
            if (cts.IsCancellationRequested || !ReferenceEquals(_inFlight, cts))
            {
                return;
            }

            DateTimeOffset now = _time.GetUtcNow();
            List<RoomSearchHitViewModel> vms = new(hits.Count);
            for (int i = 0; i < hits.Count; i++)
            {
                ChatMessageItem hit = hits[i];
                if (hit.ExpiresAtUtc <= now)
                {
                    continue;
                }

                vms.Add(new RoomSearchHitViewModel(
                    hit.RoomId,
                    hit.MessageId,
                    hit.RoomSeq,
                    hit.SenderName,
                    MessageBodyDisplay.Resolve(hit.Body, _room.ActiveRoom?.ExternalChannel, _loc),
                    RelativeTimeFormatter.FormatShort(hit.CreatedAtUtc, now, _loc),
                    this.OnJump)
                {
                    CreatedAtUtc = hit.CreatedAtUtc,
                    ExpiresAtUtc = hit.ExpiresAtUtc,
                });
            }

            if (append)
            {
                foreach (RoomSearchHitViewModel vm in vms)
                {
                    this.Results.Add(vm);
                }
            }
            else
            {
                this.Results.ReplaceAll(vms);
            }

            this.CanLoadMore = hits.Count >= PageSize;
            this.HasNoResults = this.Results.Count == 0;
            this.ResultsChanged?.Invoke();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer search or a reset.
        }
        finally
        {
            if (ReferenceEquals(_inFlight, cts))
            {
                this.IsSearching = false;
                _inFlight = null;
            }

            cts.Dispose();
        }
    }

    private void OnJump(Guid roomId, Guid messageId, long roomSeq) => _ = this.JumpAsync(roomId, messageId, roomSeq);

    private async Task JumpAsync(Guid roomId, Guid messageId, long roomSeq)
    {
        bool found = await _jump.JumpAsync(roomId, messageId, roomSeq).ConfigureAwait(true);
        this.Notice = found ? string.Empty : _loc.Get("SearchMessageUnavailable");
    }

    private void CancelInFlight()
    {
        CancellationTokenSource? previous = _inFlight;
        _inFlight = null;
        previous?.Cancel();

        this.IsSearching = false;
    }

    private void ClearResults()
    {
        this.Results.Clear();
        this.CanLoadMore = false;
        this.HasNoResults = false;
        this.Notice = string.Empty;
        _lastQuery = string.Empty;
    }
}
