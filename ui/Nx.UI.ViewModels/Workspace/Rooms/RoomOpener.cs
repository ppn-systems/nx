// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Opens a room, loads the open room again, and shows what a catch-up brought to it.</summary>
internal sealed class RoomOpener : IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly WorkspaceNavigationViewModel _navigation;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageTimelineViewModel _timeline;
    private readonly MessageComposerViewModel _composer;
    private readonly CustomerInfoViewModel _customerInfo;
    private readonly ConversationListViewModel _list;
    private bool _firstLoadDone;
    private Guid _openedFromCacheOnly;
    private bool _disposed;

    public RoomOpener(
        IWorkspaceSession session,
        RoomStateCache cache,
        WorkspaceNavigationViewModel navigation,
        ActiveRoomViewModel room,
        MessageTimelineViewModel timeline,
        MessageComposerViewModel composer,
        CustomerInfoViewModel customerInfo,
        ConversationListViewModel list)
    {
        _session = session;
        _cache = cache;
        _navigation = navigation;
        _room = room;
        _timeline = timeline;
        _composer = composer;
        _customerInfo = customerInfo;
        _list = list;
        // A message on screen, however it came, ends the placeholder at once.
        _timeline.TimelineEntries.CollectionChanged += this.OnRowsChanged;
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_room.MessagesLoading.IsShown && _timeline.TimelineEntries.OfType<ITimelineMessageRow>().Any())
        {
            _room.MessagesLoading.Stop();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timeline.TimelineEntries.CollectionChanged -= this.OnRowsChanged;
        // Closed with the workspace: no timer of theirs shows anything afterwards.
        _list.Placeholder.Close();
        _room.MessagesLoading.Close();
    }

    /// <inheritdoc cref="RoomReadMarker.AsWatched" />
    public ConversationRoomItem AsWatched(ConversationRoomItem pushed) => _timeline.ReadMarker.AsWatched(pushed);

    // Only the first load chooses a room, and only where the timeline shows beside the list.
    public Task OpenFirstAsync(bool cacheOnly, CancellationToken ct)
        => !_firstLoadDone
            && !_navigation.IsCompactLayout
            && _room.ActiveRoomId == Guid.Empty
            && _list.Conversations.Count > 0
                ? this.SelectAsync(_list.Conversations[0].RoomId, cacheOnly, ct)
                : Task.CompletedTask;

    /// <summary>A room was chosen, or the first load is done: nothing opens one by itself after this.</summary>
    public void MarkFirstLoadDone() => _firstLoadDone = true;

    /// <summary>
    /// Opens a conversation. With <paramref name="onScreen"/> false only its panels are wanted: no screen is pushed and
    /// no row of the list is selected.
    /// </summary>
    public async Task SelectAsync(Guid roomId, bool cacheOnly, CancellationToken ct, bool onScreen = true)
    {
        bool opensFromNothing = _room.ActiveRoomId == Guid.Empty;

        // The composer of a room that is open already holds what the member is writing: nothing replaces it.
        bool isAlreadyOpen = _room.ActiveRoomId == roomId;
        if (_room.ActiveRoomId != Guid.Empty && _room.ActiveRoomId != roomId)
        {
            _composer.LeaveActiveRoom();
        }

        ConversationRoomItem? room = _cache.FindRoom(roomId);
        if (room is null)
        {
            return;
        }

        // The members and the search of the room left, before anything of the chosen one loads.
        if (_room.ActiveRoomId != roomId)
        {
            _cache.SetActiveMembers([]);
            _timeline.InChatSearch.Reset();
            _room.AddMembersDialog.CloseCommand.Execute(null);
        }

        if (!isAlreadyOpen)
        {
            _room.MessagesLoading.Stop();
        }

        _room.ShowIdentity(room);

        // Now, not after the load: an answer about the room that was open must not be shown in this one.
        _room.ForgetSaveFailures();
        _timeline.History.SetRoom(room);
        _customerInfo.CustomerChannels.Refresh();
        _room.ShowSendState(room);
        _room.ShowOpenedRoomRights(room);
        _customerInfo.NotifyFriendRequestAvailability();
        _room.ShowPinnedAndSubtitle(room);

        _customerInfo.ShowRoom(room);

        this.MarkFirstLoadDone();
        _openedFromCacheOnly = cacheOnly ? roomId : Guid.Empty;
        _timeline.IsAtBottom = true;
        _timeline.FloatingNewMessageCount = 0;
        if (onScreen)
        {
            _navigation.IsMobileConversationOpen = true;
            _list.Select(roomId);
        }

        bool scrolled = false;

        // A room held already is on screen at once, its members' part of the rows following. One still to be read shows
        // nothing meanwhile, also not the rows a room left earlier may still hold.
        if (!isAlreadyOpen && _cache.HasLoadedMessages(roomId))
        {
            _timeline.RebuildTimeline(room);
            _timeline.RequestScrollToBottom();
            scrolled = true;
        }
        else if (opensFromNothing)
        {
            _timeline.ClearRows();
        }

        if (!isAlreadyOpen)
        {
            _composer.Drafts.Restore(roomId);
        }

        _room.Relationship.Refresh();

        if (!_cache.HasLoadedMessages(roomId))
        {
            // What is removed or cleared from here on stays gone, whatever the reads answer.
            using RoomLoad load = _cache.BeginLoad(roomId);
            IReadOnlyList<ChatMessageItem> shown = [];
            IReadOnlyList<ChatMessageItem>? brought = null;
            bool awaited = false;
            _timeline.ReadMarker.BeginLoading(roomId);
            try
            {
                // Cache-first: render what is on disk before any network call.
                IReadOnlyList<ChatMessageItem> cachedMessages = await _session.LoadCachedMessagesAsync(roomId, ct).ConfigureAwait(true);
                IReadOnlyList<ConversationMemberItem> cachedMembers = await _session.LoadCachedMembersAsync(roomId, ct).ConfigureAwait(true);
                // After both reads: a history can be cleared while either runs.
                cachedMessages = load.Filter(cachedMessages);
                if (cachedMessages.Count > 0 && _room.ActiveRoomId == roomId)
                {
                    // A row pushed before the disk read stays, also when the server's page does not have it.
                    if (!_cache.HasLoadedMessages(roomId))
                    {
                        HashSet<Guid> pushed = [.. _cache.CopyMessages(roomId).Select(static m => m.MessageId)];
                        shown = [.. cachedMessages.Where(m => !pushed.Contains(m.MessageId))];
                        _cache.SetRoomMessages(roomId, cachedMessages);
                    }

                    _cache.SetActiveMembers(cachedMembers);
                    _timeline.RebuildTimeline(room);
                    _timeline.RequestScrollToBottom();
                    scrolled = true;
                }
                else if (_cache.HasKept(roomId) && _room.ActiveRoomId == roomId)
                {
                    // Nothing on disk but what only this device holds: show that, without counting the room as loaded.
                    _timeline.RebuildTimeline(room);
                }

                // A room dropped meanwhile is not asked for: a closed oversee room would be read as the member's.
                if (cacheOnly || load.IsVoid)
                {
                    return;
                }

                // Nothing of the conversation is here to read meanwhile.
                awaited = cachedMessages.Count == 0 && !_cache.HasKept(roomId) && _room.ActiveRoomId == roomId;
                if (awaited)
                {
                    _room.MessagesLoading.Begin();
                }

                IReadOnlyList<ChatMessageItem> loaded = await _session.LoadMessagesAsync(roomId, ct).ConfigureAwait(true);
                if (load.IsVoid)
                {
                    return;
                }

                bool loadFailed = _session.LastMessageLoadFailed(roomId);
                IReadOnlyList<ChatMessageItem> page = load.Filter(loaded);
                // The rule of a reload, where only what the disk read put on screen can be taken away.
                _ = _cache.ApplyReloadedMessages(roomId, shown, page, keepOlder: false, keepNewer: false, keepAll: loadFailed, changes: []);
                if (!loadFailed)
                {
                    brought = page;
                    _timeline.RoomPageLoaded(roomId, page);
                }
            }
            finally
            {
                _timeline.ReadMarker.EndLoading(roomId, brought ?? shown, failed: brought is null);
                // With nothing on screen the rows do not wait for the members: names and roles follow.
                if (awaited && brought is not null && _room.ActiveRoomId == roomId && _cache.FindRoom(roomId) is { } opened)
                {
                    _timeline.RebuildTimeline(opened);
                    _timeline.RequestScrollToBottom();
                    scrolled = true;
                }

                this.SettleMessagesPlaceholder(roomId, brought is not null);
            }
        }
        else
        {
            if (!isAlreadyOpen)
            {
                IReadOnlyList<ConversationMemberItem> held = await _session.LoadCachedMembersAsync(roomId, ct).ConfigureAwait(true);
                if (_room.ActiveRoomId != roomId)
                {
                    return;
                }

                _cache.SetActiveMembers(held);
                _timeline.RebuildTimeline(room);
            }

            if (cacheOnly)
            {
                return;
            }
        }

        IReadOnlyList<ConversationMemberItem> members = await _session.LoadMembersAsync(roomId, ct).ConfigureAwait(true);
        if (_room.ActiveRoomId != roomId)
        {
            return;
        }

        _cache.SetActiveMembers(members);

        // Opening the room shown already is a way to have it built again.
        if (isAlreadyOpen)
        {
            _timeline.RebuildTimeline(room);
        }
        else
        {
            _timeline.RebuildIfBehind(room);
        }

        _ = _timeline.RefreshShownPollsAsync();
        // Once for an opening: a member who has scrolled up since is not taken back down.
        if (!scrolled)
        {
            _timeline.RequestScrollToBottom();
        }

        await this.RefreshDetailsAsync(room, members, reload: false, ct).ConfigureAwait(true);
        // Left meanwhile, or opened for its panels alone: it is not on screen, so it is neither marked read nor unmarked.
        if (!onScreen || _room.ActiveRoomId != roomId)
        {
            return;
        }

        await _timeline.ReadMarker.MarkRoomReadIfNeededAsync(room, ct).ConfigureAwait(true);
        await _list.ClearManualUnreadOnOpenAsync(room, ct).ConfigureAwait(true);

        await _composer.ClipboardLink.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
    }

    // Loading the data again is not opening a room: section, screen, drawer, scroll position and composer stay.
    public async Task RefreshAsync(ConversationRoomItem room, ConversationRoomItem? before, CancellationToken ct)
    {
        Guid roomId = room.RoomId;

        _room.ShowRoomChange(before?.RoomId == roomId ? before : room, room);
        _timeline.History.SetRoom(room);
        _customerInfo.NotifyFriendRequestAvailability();
        _room.Relationship.Refresh();

        using RoomLoad load = _cache.BeginLoad(roomId);
        IReadOnlyList<ChatMessageItem> held = _cache.CopyMessages(roomId);
        IReadOnlyList<ChatMessageItem>? brought = null;
        bool loadFailed;
        ConversationRoomItem current;
        IReadOnlyList<ConversationMemberItem> members;
        _timeline.ReadMarker.BeginLoading(roomId);
        // The open that the disk read started is a first load still; a refresh or a reconnect shows no placeholder.
        bool awaited = _openedFromCacheOnly == roomId && held.Count == 0;
        if (awaited)
        {
            _room.MessagesLoading.Begin();
        }

        try
        {
            IReadOnlyList<ChatMessageItem> loaded = await _session.LoadMessagesAsync(roomId, ct).ConfigureAwait(true);
            loadFailed = _session.LastMessageLoadFailed(roomId);
            IReadOnlyList<ChatMessageItem>? changes = loadFailed ? [] : _session.SyncedChanges(roomId);
            // As in a first opening, rows that are waited for do not wait for the members.
            bool shownEarly = awaited && !loadFailed && _room.ActiveRoomId == roomId && !load.IsVoid && _cache.FindRoom(roomId) is not null;
            if (shownEarly)
            {
                this.ShowLoaded(_cache.FindRoom(roomId)!, held, load.Filter(loaded), loadFailed, changes is null ? null : load.Filter(changes));
            }

            members = await _session.LoadMembersAsync(roomId, ct).ConfigureAwait(true);
            if (_room.ActiveRoomId != roomId || load.IsVoid || _cache.FindRoom(roomId) is not { } found)
            {
                return;
            }

            current = found;
            _cache.SetActiveMembers(members);
            IReadOnlyList<ChatMessageItem> page = load.Filter(loaded);
            if (shownEarly)
            {
                _timeline.RebuildIfBehind(current);
            }
            else
            {
                this.ShowLoaded(current, held, page, loadFailed, changes is null ? null : load.Filter(changes));
            }

            _ = _timeline.RefreshShownPollsAsync();
            if (!loadFailed)
            {
                brought = page;
            }
        }
        finally
        {
            _timeline.ReadMarker.EndLoading(roomId, brought ?? held, failed: brought is null);
            this.SettleMessagesPlaceholder(roomId, brought is not null);
        }

        await this.RefreshDetailsAsync(current, members, reload: true, ct).ConfigureAwait(true);
        // The list may count messages that the failed load did not bring.
        if (!loadFailed)
        {
            await _timeline.ReadMarker.MarkSeenRoomAsync(ct).ConfigureAwait(true);
        }

        if (_openedFromCacheOnly == roomId)
        {
            // The open that the disk read started is completed here.
            _openedFromCacheOnly = Guid.Empty;
            await _list.ClearManualUnreadOnOpenAsync(current, ct).ConfigureAwait(true);
            await _composer.ClipboardLink.RefreshClipboardSuggestionAsync().ConfigureAwait(true);
        }
    }

    private void ShowLoaded(
        ConversationRoomItem room,
        IReadOnlyList<ChatMessageItem> held,
        IReadOnlyList<ChatMessageItem> page,
        bool loadFailed,
        IReadOnlyList<ChatMessageItem>? changes)
        => _timeline.Intake.ShowReloadedMessages(room, held, page, fromLocalStore: false, loadFailed, changes);

    // As soon as the page is in, whatever else is still asked for. Of a room left meanwhile the placeholder is
    // another room's by now.
    private void SettleMessagesPlaceholder(Guid roomId, bool brought)
    {
        if (_room.ActiveRoomId != roomId)
        {
            return;
        }

        if (brought)
        {
            _room.MessagesLoading.End();
        }
        else
        {
            _room.MessagesLoading.Stop();
        }
    }

    // The changes are in the local store already, so no request goes to the server.
    public async Task ShowCaughtUpAsync(Guid roomId)
    {
        if (!_cache.HasLoadedMessages(roomId))
        {
            return;
        }

        if (_room.ActiveRoomId != roomId)
        {
            _cache.ForgetMessages(roomId);
            return;
        }

        using RoomLoad load = _cache.BeginLoad(roomId);
        IReadOnlyList<ChatMessageItem> held = _cache.CopyMessages(roomId);
        IReadOnlyList<ChatMessageItem> stored = await _session.LoadCachedMessagesAsync(roomId).ConfigureAwait(true);
        if (_disposed || _room.ActiveRoomId != roomId || _cache.FindRoom(roomId) is not { } room)
        {
            _cache.ForgetMessages(roomId);
            return;
        }

        _timeline.Intake.ShowReloadedMessages(room, held, load.Filter(stored), fromLocalStore: true, loadFailed: false, changes: []);
        _timeline.SharedMedia.Rebuild(roomId);
        await _timeline.ReadMarker.MarkSeenRoomAsync().ConfigureAwait(true);
    }

    private async Task RefreshDetailsAsync(
        ConversationRoomItem room,
        IReadOnlyList<ConversationMemberItem> members,
        bool reload,
        CancellationToken ct)
    {
        DetailsSubPane pane = _room.DetailsDrawer.SubPane;
        _room.ShowDetails(room, members);
        if (reload)
        {
            _room.DetailsDrawer.SubPane = pane;
        }

        await _customerInfo.LoadDetailsAsync(room, ct).ConfigureAwait(true);
        if (_room.ActiveRoomId != room.RoomId)
        {
            return;
        }

        _timeline.SharedMedia.Rebuild(room.RoomId);
        if (!reload)
        {
            _timeline.InChatSearch.Reset();
        }

        await _room.LoadDetailsAsync(room, ct).ConfigureAwait(true);
    }
}
