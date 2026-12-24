// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>Debounced message search over all rooms, driven by the main sidebar search box.</summary>
public sealed partial class SidebarMessageSearchViewModel : ObservableObject
{
    /// <summary>Hits requested per search.</summary>
    public const int PageSize = 30;

    /// <summary>Quiet time after the last keystroke before the server is called.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly MessageJumpCoordinator _jump;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<WorkspaceSection> _activeSection;
    private CancellationTokenSource? _inFlight;
    private string _query = string.Empty;

    // The last hit the server returned, shown or not: the next page follows it.
    private MessageSearchCursor? _next;

    // What left the member's view while the running request was out: its answer can predate that.
    private List<MessageRemoval>? _missed;

    /// <summary>Creates the sidebar message search.</summary>
    public SidebarMessageSearchViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        MessageJumpCoordinator jump,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<WorkspaceSection> activeSection)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(jump);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(activeSection);
        _session = session;
        _loc = localization;
        _time = time;
        _jump = jump;
        _findRoom = findRoom;
        _activeSection = activeSection;
    }

    /// <summary>Message hits shown under the room-title matches.</summary>
    public ObservableRangeList<SidebarMessageHitViewModel> Results { get; } = [];

    /// <summary>Completes when the latest search run has finished (awaited by tests).</summary>
    public Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>True while the trimmed query is long enough to search.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>True while a search is pending or running.</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; set; }

    /// <summary>True only after a completed search that kept no hits.</summary>
    [ObservableProperty]
    public partial bool HasNoResults { get; set; }

    /// <summary>True when the last page was full, so another page may exist.</summary>
    [ObservableProperty]
    public partial bool CanLoadMore { get; set; }

    /// <summary>True when the latest search or page load did not work: refused, failed or unanswered.</summary>
    [ObservableProperty]
    public partial bool HasFailed { get; set; }

    /// <summary>True when the query is long enough but the section on screen has no message search.</summary>
    [ObservableProperty]
    public partial bool IsNotSearched { get; set; }

    /// <summary>Inline notice shown when a hit could not be opened.</summary>
    [ObservableProperty]
    public partial string Notice { get; set; } = string.Empty;

    // Messages that left the member's view since the search.
    internal void Remove(MessageRemoval removal)
    {
        _missed?.Add(removal);
        bool removed = false;
        for (int i = this.Results.Count - 1; i >= 0; i--)
        {
            SidebarMessageHitViewModel hit = this.Results[i];
            if (removal.Covers(hit.RoomId, hit.MessageId, hit.RoomSeq))
            {
                this.Results.RemoveAt(i);
                removed = true;
            }
        }

        if (removed && this.Results.Count == 0)
        {
            this.HasNoResults = !this.IsSearching && !this.HasFailed && !this.CanLoadMore;
        }
    }

    /// <summary>Applies the raw sidebar query: short queries deactivate, longer ones start a debounced search.</summary>
    public void SetQuery(string? raw)
    {
        this.CancelInFlight();
        string trimmed = (raw ?? string.Empty).Trim();
        string query = trimmed.Length > RoomInChatSearchViewModel.MaxQueryLength ? trimmed[..RoomInChatSearchViewModel.MaxQueryLength] : trimmed;
        if (query.Length < RoomInChatSearchViewModel.MinQueryLength)
        {
            this.ClearState();
            return;
        }

        // The Me tab shows no hits; leaving it asks again for the section shown then.
        WorkspaceSection section = _activeSection();
        if (section == WorkspaceSection.PersonalMe)
        {
            this.ClearState();
            return;
        }

        this.IsActive = true;
        this.HasNoResults = false;
        this.HasFailed = false;
        this.Notice = string.Empty;
        // The hits on screen answered the earlier query: there is no further page of the new one yet.
        this.CanLoadMore = false;

        // The server searches internal messages only, so a customer section is not asked: "nothing found" would be untrue.
        this.IsNotSearched = section == WorkspaceSection.Omnichannel;
        if (this.IsNotSearched)
        {
            this.Results.Clear();
            this.IsSearching = false;
            this.Settled = Task.CompletedTask;
            return;
        }

        _query = query;
        this.Start(Debounce, before: null);
    }

    /// <summary>Clears the in-memory results and cancels any search; never touches local data.</summary>
    public void Reset()
    {
        this.CancelInFlight();
        this.ClearState();
    }

    // Offered on the line that says the search did not work.
    [RelayCommand]
    private void Retry()
    {
        this.CancelInFlight();
        this.HasFailed = false;
        // A further page that failed is asked for again; what is shown stays.
        this.Start(TimeSpan.Zero, this.CanLoadMore ? _next : null);
    }

    [RelayCommand]
    private void LoadMore()
    {
        if (!this.CanLoadMore || this.IsSearching || _next is not { } next)
        {
            return;
        }

        this.HasFailed = false;
        this.Start(TimeSpan.Zero, next);
    }

    private void Start(TimeSpan delay, MessageSearchCursor? before)
    {
        this.IsSearching = true;
        CancellationTokenSource cts = new();
        _inFlight = cts;
        this.Settled = this.RunAsync(_query, delay, before, cts);
    }

    private async Task RunAsync(string query, TimeSpan delay, MessageSearchCursor? before, CancellationTokenSource cts)
    {
        List<MessageRemoval> missed = [];
        try
        {
            await Task.Delay(delay, _time, cts.Token).ConfigureAwait(true);
            _missed = missed;
            MessageSearchPage page = await _session
                .SearchRoomMessagesAsync(Guid.Empty, query, null, null, null, PageSize, before, cts.Token)
                .ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (page.Status != OpStatus.Ok)
            {
                // The hits on screen answered an earlier query, unless it was a further page of this one.
                if (before is null)
                {
                    this.Results.Clear();
                }

                this.HasNoResults = false;
                this.HasFailed = true;
                return;
            }

            IReadOnlyList<ChatMessageItem> hits = page.Messages;
            DateTimeOffset now = _time.GetUtcNow();
            WorkspaceSection section = _activeSection();
            List<SidebarMessageHitViewModel> vms = new(hits.Count);
            for (int i = 0; i < hits.Count; i++)
            {
                ChatMessageItem hit = hits[i];
                ConversationRoomItem? room = _findRoom(hit.RoomId);
                if (room is null || room.Section != section || missed.Exists(r => r.Covers(hit.RoomId, hit.MessageId, hit.RoomSeq)))
                {
                    continue;
                }

                vms.Add(new SidebarMessageHitViewModel(
                    hit.RoomId,
                    hit.MessageId,
                    hit.RoomSeq,
                    room.Title,
                    hit.SenderName,
                    SearchSnippetBuilder.Build(MessageBodyDisplay.Resolve(hit.Body, room.ExternalChannel, _loc), query),
                    RelativeTimeFormatter.FormatShort(hit.CreatedAtUtc, now, _loc),
                    this.OnJump));
            }

            if (before is null)
            {
                this.Results.ReplaceAll(vms);
            }
            else
            {
                foreach (SidebarMessageHitViewModel vm in vms)
                {
                    this.Results.Add(vm);
                }
            }

            // From what the server returned: a page of which nothing is shown still leads to the next one.
            _next = hits.Count > 0 ? new MessageSearchCursor(hits[^1].CreatedAtUtc, hits[^1].MessageId) : null;
            this.CanLoadMore = hits.Count >= PageSize;
            this.HasNoResults = this.Results.Count == 0 && !this.CanLoadMore;
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer query or a reset.
        }
        finally
        {
            if (ReferenceEquals(_inFlight, cts))
            {
                this.IsSearching = false;
                _inFlight = null;
                _missed = null;
            }

            cts.Dispose();
        }
    }

    private void OnJump(Guid roomId, Guid messageId, long roomSeq) => _ = this.JumpAsync(roomId, messageId, roomSeq);

    private async Task JumpAsync(Guid roomId, Guid messageId, long roomSeq)
    {
        this.Notice = string.Empty;
        string failure = await _jump.JumpAsync(roomId, messageId, roomSeq, _loc).ConfigureAwait(true);
        if (failure.Length > 0)
        {
            this.Notice = failure;
        }
    }

    private void CancelInFlight()
    {
        CancellationTokenSource? previous = _inFlight;
        _inFlight = null;
        previous?.Cancel();
    }

    private void ClearState()
    {
        this.Results.Clear();
        this.IsActive = false;
        this.IsSearching = false;
        this.HasNoResults = false;
        this.HasFailed = false;
        this.IsNotSearched = false;
        this.CanLoadMore = false;
        this.Notice = string.Empty;
        this.Settled = Task.CompletedTask;
    }
}
