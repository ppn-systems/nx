// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// Message search of the details drawer: explicit (Enter / button) search by words, sender and time, keyset paging and
/// jump-to-message.
/// </summary>
public sealed partial class RoomInChatSearchViewModel : ObservableObject
{
    /// <summary>Hits requested per page.</summary>
    public const int PageSize = 30;

    /// <summary>Minimum trimmed query length that triggers a search.</summary>
    public const int MinQueryLength = 2;

    /// <summary>Maximum query length sent to the server (mirrors the server cap).</summary>
    public const int MaxQueryLength = 200;

    // The name ChatAttachmentPreview.Create gives an attachment that has none.
    private const string UnnamedAttachment = "attachment";

    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly MessageJumpCoordinator _jump;
    private readonly Func<IReadOnlyList<ConversationMemberItem>> _members;
    private CancellationTokenSource? _inFlight;
    private SearchRequest _last;

    // The last hit the server returned, shown or not: the next page follows it.
    private MessageSearchCursor? _next;

    // What left the member's view while the running request was out: its answer can predate that.
    private List<MessageRemoval>? _missed;

    /// <summary>Creates the search over the active-room context.</summary>
    public RoomInChatSearchViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        MessageJumpCoordinator jump,
        Func<IReadOnlyList<ConversationMemberItem>> members)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(jump);
        ArgumentNullException.ThrowIfNull(members);
        _session = session;
        _loc = localization;
        _time = time;
        _room = room;
        _jump = jump;
        _members = members;
        this.Filters = new SharedMediaTabViewModel(localization, time, supportsSearch: false);
        this.Filters.PropertyChanged += this.OnFiltersChanged;
    }

    /// <summary>The sender and time choices, the same as those of the media storage panel.</summary>
    public SharedMediaTabViewModel Filters { get; }

    /// <summary>Raised when the shown hits changed.</summary>
    internal event Action? ResultsChanged;

    /// <summary>When the next shown hit ends; <see langword="null"/> when none can.</summary>
    internal DateTimeOffset? NextEnd => this.Results.Min(static hit => hit.ExpiresAtUtc);

    // Messages that left the member's view, or that ended by the end their own hit carries, held in the timeline or not.
    internal void Remove(MessageRemoval removal)
    {
        _missed?.Add(removal);
        DateTimeOffset now = _time.GetUtcNow();
        bool removed = false;
        for (int i = this.Results.Count - 1; i >= 0; i--)
        {
            RoomSearchHitViewModel hit = this.Results[i];
            if (removal.Covers(hit.RoomId, hit.MessageId, hit.RoomSeq) || hit.ExpiresAtUtc <= now)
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
            this.HasNoResults = !this.IsSearching && !this.HasFailed && !this.CanLoadMore;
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

    /// <summary>True when the latest search or page load did not work: refused, failed or unanswered.</summary>
    [ObservableProperty]
    public partial bool HasFailed { get; set; }

    /// <summary>Inline notice shown when a hit could not be opened (for example, it expired since the search).</summary>
    [ObservableProperty]
    public partial string Notice { get; set; } = string.Empty;

    /// <summary>True when <see cref="HintText"/> should be shown: before a search, or while a short text is left out.</summary>
    public bool ShowHint
        => !this.IsSearching && (this.LeavesTextOut || (!this.HasFailed && !this.HasNoResults && !this.CanLoadMore && this.Results.Count == 0));

    /// <summary>What a search needs, or what it will leave out.</summary>
    public string HintText
        => this.LeavesTextOut
            ? _loc.SearchShortTextLeftOutHint
            : this.Filters.IsFiltered ? _loc.SearchByFiltersHint : _loc.SearchMinLengthHint;

    private bool LeavesTextOut
        => this.Filters.IsFiltered && NormalizeQuery(this.Query).Length is > 0 and < MinQueryLength;

    /// <summary>Re-reads the localized hint.</summary>
    internal void NotifyLocaleChanged() => this.OnPropertyChanged(nameof(this.HintText));

    /// <summary>Offers the signed-in member and the members of the open room as senders.</summary>
    public void RefreshSenders()
    {
        Guid selfId = _session.Account.MemberId;
        ConversationMemberItem? self = null;
        List<SharedMediaSenderOption> others = [];
        foreach (ConversationMemberItem member in _members())
        {
            if (member.MemberId == selfId)
            {
                self = member;
                continue;
            }

            others.Add(new SharedMediaSenderOption(
                member.MemberId,
                member.DisplayName,
                false,
                VietnameseTextFolder.ExtractInitials(member.DisplayName),
                member.AvatarColorIndex));
        }

        SharedMediaSenderOption mine = new(
            selfId,
            _loc.MediaStorageSenderYouOption,
            true,
            VietnameseTextFolder.ExtractInitials(self?.DisplayName ?? _session.Account.DisplayName),
            self?.AvatarColorIndex ?? AvatarPalette.FromId(selfId));
        this.Filters.SetSenders(mine, others);
    }

    /// <summary>Clears the results, the keyword and the filters and cancels any in-flight search.</summary>
    public void Reset()
    {
        this.CancelInFlight();
        this.ClearResults();
        this.Query = string.Empty;
        this.Filters.ClearFiltersCommand.Execute(null);
        this.Filters.SetSenders(null, []);
    }

    partial void OnIsSearchingChanged(bool value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.ShowHint));
    }

    partial void OnHasNoResultsChanged(bool value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.ShowHint));
    }

    partial void OnHasFailedChanged(bool value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.ShowHint));
    }

    partial void OnCanLoadMoreChanged(bool value)
    {
        _ = value;
        this.OnPropertyChanged(nameof(this.ShowHint));
    }

    partial void OnQueryChanged(string value)
    {
        _ = value;
        this.NotifyHint();
    }

    private void OnFiltersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SharedMediaTabViewModel.IsFiltered))
        {
            this.NotifyHint();
        }
    }

    private void NotifyHint()
    {
        this.OnPropertyChanged(nameof(this.ShowHint));
        this.OnPropertyChanged(nameof(this.HintText));
    }

    /// <summary>Searches the active room for <see cref="Query"/> and the filters, replacing the results.</summary>
    [RelayCommand]
    private async Task ExecuteAsync()
    {
        string query = NormalizeQuery(this.Query);
        if (query.Length < MinQueryLength)
        {
            query = string.Empty;
        }

        this.Notice = string.Empty;
        if (query.Length == 0 && !this.Filters.IsFiltered)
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

        (DateTimeOffset? fromUtc, DateTimeOffset? toUtc) = this.Filters.TimeWindow();
        _last = new SearchRequest(roomId, query, this.Filters.SelectedSender.SenderId, fromUtc, toUtc);
        await this.RunAsync(_last, before: null, append: false).ConfigureAwait(true);
    }

    /// <summary>Loads the next page after the last hit.</summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!this.CanLoadMore || this.IsSearching || _next is not { } next)
        {
            return;
        }

        await this.RunAsync(_last, next, append: true).ConfigureAwait(true);
    }

    private static string NormalizeQuery(string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        return trimmed.Length > MaxQueryLength ? trimmed[..MaxQueryLength] : trimmed;
    }

    // The words of a hit; without any, the file it carries, or the word for its kind.
    private string Snippet(ChatMessageItem hit)
    {
        if (!string.IsNullOrWhiteSpace(hit.Body) || hit.Attachment is not { } attachment)
        {
            return MessageBodyDisplay.Resolve(hit.Body, _room.ActiveRoom?.ExternalChannel, _loc);
        }

        if (!string.Equals(attachment.FileName, UnnamedAttachment, StringComparison.Ordinal))
        {
            return attachment.FileName;
        }

        LastMessageAttachmentKind kind = attachment.IsImage
            ? LastMessageAttachmentKind.Image
            : attachment.IsVideo ? LastMessageAttachmentKind.Video : LastMessageAttachmentKind.File;
        return RoomPreviewText.Body(false, null, kind, null, _loc);
    }

    private async Task RunAsync(SearchRequest request, MessageSearchCursor? before, bool append)
    {
        this.CancelInFlight();
        CancellationTokenSource cts = new();
        _inFlight = cts;
        this.IsSearching = true;
        this.HasFailed = false;
        List<MessageRemoval> missed = [];
        _missed = missed;
        try
        {
            MessageSearchPage page = await _session
                .SearchRoomMessagesAsync(request.RoomId, request.Query, request.SenderId, request.FromUtc, request.ToUtc, PageSize, before, cts.Token)
                .ConfigureAwait(true);
            if (cts.IsCancellationRequested || !ReferenceEquals(_inFlight, cts))
            {
                return;
            }

            if (page.Status != OpStatus.Ok)
            {
                // A further page that failed leaves what is shown, and "load more" to ask again.
                if (!append)
                {
                    this.Results.Clear();
                    this.CanLoadMore = false;
                }

                // Pages that found nothing said so; beside the error line that would be a second answer.
                this.HasNoResults = false;
                this.HasFailed = true;
                return;
            }

            IReadOnlyList<ChatMessageItem> hits = page.Messages;
            DateTimeOffset now = _time.GetUtcNow();
            List<RoomSearchHitViewModel> vms = new(hits.Count);
            for (int i = 0; i < hits.Count; i++)
            {
                ChatMessageItem hit = hits[i];
                if (hit.ExpiresAtUtc <= now || missed.Exists(r => r.Covers(hit.RoomId, hit.MessageId, hit.RoomSeq)))
                {
                    continue;
                }

                vms.Add(new RoomSearchHitViewModel(
                    hit.RoomId,
                    hit.MessageId,
                    hit.RoomSeq,
                    hit.SenderName,
                    this.Snippet(hit),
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

            _next = hits.Count > 0 ? new MessageSearchCursor(hits[^1].CreatedAtUtc, hits[^1].MessageId) : null;
            this.CanLoadMore = hits.Count >= PageSize;
            this.HasNoResults = this.Results.Count == 0 && !this.CanLoadMore;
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

        this.IsSearching = false;
    }

    private void ClearResults()
    {
        this.Results.Clear();
        this.CanLoadMore = false;
        this.HasNoResults = false;
        this.HasFailed = false;
        this.Notice = string.Empty;
        _last = default;
        _next = null;
    }

    // What a search asked for, so that a further page asks for the same, whatever the controls say by then.
    private readonly record struct SearchRequest(Guid RoomId, string Query, Guid? SenderId, DateTimeOffset? FromUtc, DateTimeOffset? ToUtc);
}
