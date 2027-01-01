// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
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
    private readonly MessageSearchRun _run;
    private string _query = string.Empty;
    private readonly Func<Guid, RemovedFileKind> _removedFileOf;
    // The shown hits whose words are those of their file, not of the member.
    private readonly HashSet<Guid> _fileHits = [];

    /// <summary>Creates the sidebar message search.</summary>
    public SidebarMessageSearchViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        TimeProvider time,
        MessageJumpCoordinator jump,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<WorkspaceSection> activeSection,
        Func<Guid, RemovedFileKind>? removedFileOf = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(jump);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(activeSection);
        _removedFileOf = removedFileOf ?? (static _ => RemovedFileKind.None);
        _session = session;
        _loc = localization;
        _time = time;
        _jump = jump;
        _findRoom = findRoom;
        _activeSection = activeSection;
        _run = new MessageSearchRun(PageSize, value => this.IsSearching = value);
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
        _run.Left(removal);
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

    // An administrator removed files: a hit that showed one says so. A hit with words of its own keeps them.
    internal void ApplyRemovedFiles(IReadOnlyList<ChatMessageItem> removed)
    {
        for (int i = 0; i < this.Results.Count; i++)
        {
            SidebarMessageHitViewModel hit = this.Results[i];
            ChatMessageItem? row = removed.FirstOrDefault(m => m.MessageId == hit.MessageId);
            if (row is not null && _fileHits.Contains(hit.MessageId))
            {
                this.Results[i] = hit.Showing(new SearchSnippet(RoomPreviewText.RemovedFileNotice(row.RemovedFile, _loc), string.Empty, string.Empty));
            }
        }
    }

    // The words of a hit; those of a removed file give way to the notice.
    private SearchSnippet Snippet(ChatMessageItem hit, ConversationRoomItem room, string query)
    {
        // The answer can be older than what this device knows of the message by now.
        RemovedFileKind removed = hit.RemovedFile != RemovedFileKind.None ? hit.RemovedFile : _removedFileOf(hit.MessageId);
        bool showsFile = hit.Attachment is { } file
            ? string.IsNullOrWhiteSpace(hit.Body) || RoomPreviewRules.IsGeneratedAttachmentText(hit.Body, file.FileName)
            : removed != RemovedFileKind.None && string.IsNullOrWhiteSpace(hit.Body);
        _ = showsFile ? _fileHits.Add(hit.MessageId) : _fileHits.Remove(hit.MessageId);
        return showsFile && removed != RemovedFileKind.None
            ? new SearchSnippet(RoomPreviewText.RemovedFileNotice(removed, _loc), string.Empty, string.Empty)
            : SearchSnippetBuilder.Build(MessageBodyDisplay.Resolve(hit.Body, room.ExternalChannel, _loc), query);
    }

    /// <summary>Applies the raw sidebar query: short queries deactivate, longer ones start a debounced search.</summary>
    public void SetQuery(string? raw)
    {
        _run.Cancel();
        string trimmed = (raw ?? string.Empty).Trim();
        string query = trimmed.Length > RoomMessageSearchViewModel.MaxQueryLength ? trimmed[..RoomMessageSearchViewModel.MaxQueryLength] : trimmed;
        if (query.Length < RoomMessageSearchViewModel.MinQueryLength)
        {
            this.ClearState();
            return;
        }

        // The Me tab and the contacts show no hits; leaving them asks again for the section shown then.
        WorkspaceSection section = _activeSection();
        if (section is WorkspaceSection.PersonalMe or WorkspaceSection.Contacts)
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
            this.Settled = Task.CompletedTask;
            return;
        }

        _query = query;
        this.Start(Debounce, before: null);
    }

    /// <summary>Clears the in-memory results and cancels any search; never touches local data.</summary>
    public void Reset()
    {
        _run.Cancel();
        this.ClearState();
    }

    // Offered on the line that says the search did not work.
    [RelayCommand]
    private void Retry()
    {
        this.HasFailed = false;
        // A further page that failed is asked for again; what is shown stays.
        this.Start(TimeSpan.Zero, this.CanLoadMore ? _run.Next : null);
    }

    [RelayCommand]
    private void LoadMore()
    {
        if (!this.CanLoadMore || this.IsSearching || _run.Next is not { } next)
        {
            return;
        }

        this.HasFailed = false;
        this.Start(TimeSpan.Zero, next);
    }

    private void Start(TimeSpan delay, MessageSearchCursor? before)
    {
        string query = _query;
        this.Settled = _run.RunAsync(
            async ct =>
            {
                await Task.Delay(delay, _time, ct).ConfigureAwait(true);
                return await _session
                    .SearchRoomMessagesAsync(Guid.Empty, query, null, null, null, PageSize, before, ct)
                    .ConfigureAwait(true);
            },
            (page, more) => this.Show(page, more, query, append: before is not null));
    }

    private void Show(MessageSearchPage page, bool more, string query, bool append)
    {
        if (page.Status != OpStatus.Ok)
        {
            // The hits on screen answered an earlier query, unless it was a further page of this one.
            if (!append)
            {
                this.Results.Clear();
            }

            this.HasFailed = true;
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        WorkspaceSection section = _activeSection();
        List<SidebarMessageHitViewModel> vms = new(page.Messages.Count);
        foreach (ChatMessageItem hit in page.Messages)
        {
            ConversationRoomItem? room = _findRoom(hit.RoomId);
            if (room is null || room.Section != section)
            {
                continue;
            }

            vms.Add(new SidebarMessageHitViewModel(
                hit.RoomId,
                hit.MessageId,
                hit.RoomSeq,
                room.Title,
                hit.SenderName,
                this.Snippet(hit, room, query),
                RelativeTimeFormatter.FormatShort(hit.CreatedAtUtc, now, _loc),
                this.OnJump));
        }

        if (append)
        {
            foreach (SidebarMessageHitViewModel vm in vms)
            {
                this.Results.Add(vm);
            }
        }
        else
        {
            this.Results.ReplaceAll(vms);
        }

        this.CanLoadMore = more;
        this.HasNoResults = this.Results.Count == 0 && !this.CanLoadMore;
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

    private void ClearState()
    {
        this.Results.Clear();
        this.IsActive = false;
        this.HasNoResults = false;
        this.HasFailed = false;
        this.IsNotSearched = false;
        this.Notice = string.Empty;
        this.Settled = Task.CompletedTask;
    }
}
