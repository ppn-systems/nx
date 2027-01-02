// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.State;
using Nx.UI.ViewModels.Workspace.Timeline;

namespace Nx.UI.ViewModels.Workspace.Loading;

/// <summary>Fills every pane of the workspace: first from the local store, then from the server.</summary>
internal sealed class WorkspaceLoader
{
    private readonly IWorkspaceSession _session;
    private readonly RoomStateCache _cache;
    private readonly LocalizationService _loc;
    private readonly WorkspacePreferenceState _preferences;
    private readonly RoomDraftStore _draftStore;
    private readonly RoomListReloader _roomList;
    private readonly RoomOpener _opener;
    private readonly RoomCloser _closer;
    private readonly ActiveRoomViewModel _room;
    private readonly MessageTimelineViewModel _timeline;
    private readonly MessageComposerViewModel _composer;
    private readonly CustomerInfoViewModel _customerInfo;
    private readonly OmnichannelActions _omnichannel;
    private readonly ConversationListViewModel _list;
    private readonly ContactsViewModel _contacts;
    private readonly Func<bool> _isOnline;
    private readonly Func<Task> _loadStrangerSetting;

    public WorkspaceLoader(
        IWorkspaceSession session,
        RoomStateCache cache,
        LocalizationService localization,
        WorkspacePreferenceState preferences,
        RoomDraftStore draftStore,
        RoomListReloader roomList,
        RoomOpener opener,
        RoomCloser closer,
        ActiveRoomViewModel room,
        MessageTimelineViewModel timeline,
        MessageComposerViewModel composer,
        CustomerInfoViewModel customerInfo,
        OmnichannelActions omnichannel,
        ConversationListViewModel list,
        ContactsViewModel contacts,
        Func<bool> isOnline,
        Func<Task> loadStrangerSetting)
    {
        _session = session;
        _cache = cache;
        _loc = localization;
        _preferences = preferences;
        _draftStore = draftStore;
        _roomList = roomList;
        _opener = opener;
        _closer = closer;
        _room = room;
        _timeline = timeline;
        _composer = composer;
        _customerInfo = customerInfo;
        _omnichannel = omnichannel;
        _list = list;
        _contacts = contacts;
        _isOnline = isOnline;
        _loadStrangerSetting = loadStrangerSetting;
        _list.Reload = this.RetryAsync;
        _omnichannel.RightsChanged += _list.RefreshEmptyState;
        _customerInfo.AccountNoticesChanged += _list.RefreshEmptyState;
    }

    /// <summary>The local store first, then the server, which replaces what the store gave.</summary>
    public async Task InitializeAsync(CancellationToken ct)
    {
        bool renderedFromCache = await this.LoadStoredAsync(ct).ConfigureAwait(true);
        await this.LoadServerAsync(renderedFromCache, ct).ConfigureAwait(true);
    }

    /// <summary>The first part of the first load: what the local store holds. True when it showed rooms.</summary>
    public Task<bool> LoadStoredAsync(CancellationToken ct)
    {
        _list.BeginFirstLoad();
        return this.RenderCachedWorkspaceAsync(ct);
    }

    /// <summary>The second part: the server's lists. With rooms from the store on screen, a failure leaves them there.</summary>
    public async Task LoadServerAsync(bool renderedFromCache, CancellationToken ct)
    {
        if (!_isOnline())
        {
            _list.EndFirstLoad(chatsAnswered: false, inboxAnswered: false);
            return;
        }

        if (!renderedFromCache)
        {
            await this.LoadNetworkAsync(false, ct).ConfigureAwait(true);
            return;
        }

        try
        {
            await this.LoadNetworkAsync(true, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Network failure: the cached UI rendered in phase 1 stays intact.
        }
    }

    private async Task<bool> RenderCachedWorkspaceAsync(CancellationToken ct)
    {
        try
        {
            bool hasRooms = await _roomList.ApplyStoredAsync(ct).ConfigureAwait(true);
            IReadOnlyList<ConversationLabelItem> cachedLabels = await _session.LoadCachedLabelsAsync(ct).ConfigureAwait(true);
            IReadOnlyDictionary<Guid, string> savedPaths = await _session.LoadSavedAttachmentPathsAsync(ct).ConfigureAwait(true);
            _cache.LoadSavedAttachmentPaths(savedPaths);
            _cache.Restore(await _session.LoadKeptMessagesAsync(ct).ConfigureAwait(true) ?? []);
            if (_preferences.Current.AutoRestoreDrafts)
            {
                IReadOnlyDictionary<Guid, RoomDraftState> drafts = await _session.LoadDraftsAsync(ct).ConfigureAwait(true);
                _draftStore.Load(drafts);
            }

            if (!hasRooms)
            {
                return false;
            }

            _room.NotifySharingBlockedChanged();
            using (_list.HoldRefresh())
            {
                _list.Labels.ApplyLabels(cachedLabels);
                _list.RebuildFilterTabs();
                _list.RefreshConversationList();
            }

            await _opener.OpenFirstAsync(true, ct).ConfigureAwait(true);

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The cache is an optimization: a failed disk read falls through to the network path.
            return false;
        }
    }

    public async Task LoadNetworkAsync(bool renderedFromCache, CancellationToken ct)
    {
        _list.BeginFirstLoad();
        (bool Chats, bool Inbox) answered = (false, false);
        try
        {
            (bool applied, ConversationRoomItem? openBefore) = await _roomList.ReloadAsync(ct).ConfigureAwait(true);
            if (!applied)
            {
                // The connection dropped or the workspace closed; the resync after a reconnect loads everything.
                return;
            }

            answered = this.Answered();
            await this.ShowServerWorkspaceAsync(renderedFromCache, openBefore, ct).ConfigureAwait(true);
        }
        finally
        {
            _list.EndFirstLoad(answered.Chats, answered.Inbox);
        }
    }

    // Which lists the server answered for; one that came after the connection dropped is the stored one.
    private (bool Chats, bool Inbox) Answered()
        => (_isOnline() && !_session.LastRoomListLoadFailed, _isOnline() && !_session.LastConversationListLoadFailed);

    // Everything that follows the room list the server's load put in the cache. The open room is refreshed first: what it
    // needs to show is not held up by a list that is slow or fails.
    private async Task ShowServerWorkspaceAsync(bool renderedFromCache, ConversationRoomItem? openBefore, CancellationToken ct)
    {
        _omnichannel.ReadPermissions();
        _room.NotifySharingBlockedChanged();
        if (renderedFromCache)
        {
            // Saving the draft asks for a refresh too: one for both.
            using ConversationListViewModel.RefreshHold hold = _list.HoldRefresh();
            _list.RebuildFilterTabs();
            _list.RefreshConversationList();

            // Persist the composer text, then make every other room load its changes when it is opened.
            _composer.Drafts.SaveActive();
            _cache.ClearMessages(_room.ActiveRoomId);
        }

        Task openRoom = this.RefreshOpenRoomAsync(openBefore, ct);
        await Task.WhenAll(openRoom, this.ShowListsAsync(renderedFromCache, ct)).ConfigureAwait(true);

        // Signed out or replaced while the lists were out: no room is opened in a workspace that is gone.
        if (_roomList.IsDisposed)
        {
            return;
        }

        // Chosen only now: which conversation is a stranger's is known once the contacts are in.
        if (_room.ActiveRoomId == Guid.Empty)
        {
            await _opener.OpenFirstAsync(false, ct).ConfigureAwait(true);
        }

        _opener.MarkFirstLoadDone();
    }

    private async Task RefreshOpenRoomAsync(ConversationRoomItem? openBefore, CancellationToken ct)
    {
        Guid openId = _room.ActiveRoomId;
        if (openId == Guid.Empty)
        {
            return;
        }

        if (_cache.FindRoom(openId) is { } open)
        {
            await _opener.RefreshAsync(open, openBefore, ct).ConfigureAwait(true);
        }
        else
        {
            _closer.CloseGone(openId);
        }
    }

    // None of these reads needs another, so they run together and are applied in the order written here. The contacts apply
    // themselves when their read answers, which draws the list, and are drawn again when the labels they show are applied.
    // A failure of theirs does not keep the other lists out.
    private async Task ShowListsAsync(bool renderedFromCache, CancellationToken ct)
    {
        Task<LoadQuickRepliesResult> repliesRead = _session.QuickReplies.LoadQuickRepliesAsync(ct);
        Task<IReadOnlyList<ConversationLabelItem>> labelsRead = _session.Labels.LoadLabelsAsync(ct);
        Task<IReadOnlyList<ConversationLabelItem>> omnichannelLabelsRead = _session.Tags.LoadLabelsAsync(ct);
        Task<IReadOnlyList<ChannelAccountNoticeItem>> noticesRead = _session.ChannelAccounts.LoadChannelAccountNoticesAsync(ct);
        Task contactsRead = _contacts.RefreshAsync(ct);
        if (!renderedFromCache)
        {
            // Which conversation is a stranger's comes with the contacts: with nothing stored, the list is first drawn when
            // that read has ended, also when it failed.
            _ = await Task.WhenAny(contactsRead).ConfigureAwait(true);
            _list.RebuildFilterTabs();
            if (!contactsRead.IsCompletedSuccessfully)
            {
                _list.RefreshConversationList();
            }
        }

        await Task.WhenAll(repliesRead, labelsRead, omnichannelLabelsRead, noticesRead).ConfigureAwait(true);

        LoadQuickRepliesResult repliesResult = await repliesRead.ConfigureAwait(true);
        IReadOnlyList<QuickReplyTemplate> replies = repliesResult?.Templates ?? [];
        if (repliesResult is not null && repliesResult.Status is not (OpStatus.Ok or OpStatus.Forbidden))
        {
            _omnichannel.ShowError(OmnichannelAction.Load, Guid.Empty, _loc.OmnichannelLoadFailed);
        }
        else
        {
            _omnichannel.ClearError(OmnichannelAction.Load, Guid.Empty);
        }

        _customerInfo.ApplyChannelAccountNotices(await noticesRead.ConfigureAwait(true));
        _cache.ReplaceQuickReplies(replies);
        _composer.ShowQuickReplies(replies);
        IReadOnlyList<ConversationLabelItem> labels = await labelsRead.ConfigureAwait(true);
        IReadOnlyList<ConversationLabelItem> omnichannelLabels = await omnichannelLabelsRead.ConfigureAwait(true);
        using (_list.HoldRefresh())
        {
            _list.Labels.ApplyLabels(labels);
            _list.OmnichannelLabels.ApplyLabels(omnichannelLabels);
        }

        await contactsRead.ConfigureAwait(true);

        _list.RebuildFilterTabs();
        _customerInfo.OmnichannelAssignment.RefreshLocalizedText();
        _room.GroupParticipants.RefreshLocalizedText();
        _timeline.History.RefreshLocalizedText();
        _composer.Autocomplete.ChannelMentionPicker.RefreshLocalizedText();
    }

    // The "try again" of the empty list: a failure stays on the list, which already says it.
    private async Task RetryAsync()
    {
        try
        {
            await this.InitializeAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The load has ended without an answer, and the list shows that.
        }
    }

    /// <summary>The right to read customer conversations is back: the list and what its pane needs, loaded once.</summary>
    public async Task LoadCustomerConversationsAsync()
    {
        _list.BeginInboxReload();
        bool answered = false;
        try
        {
            (bool applied, _) = await _roomList.ReloadAsync(CancellationToken.None).ConfigureAwait(true);
            if (!applied)
            {
                return;
            }

            answered = this.Answered().Inbox;
            LoadQuickRepliesResult replies = await _session.QuickReplies.LoadQuickRepliesAsync().ConfigureAwait(true);
            IReadOnlyList<ConversationLabelItem> labels = await _session.Tags.LoadLabelsAsync().ConfigureAwait(true);
            if (_roomList.IsDisposed)
            {
                return;
            }

            _cache.ReplaceQuickReplies(replies?.Templates ?? []);
            _composer.ShowQuickReplies(replies?.Templates ?? []);
            // Applying the labels also redraws the conversation list.
            _list.OmnichannelLabels.ApplyLabels(labels);
        }
        finally
        {
            _list.EndInboxLoad(answered);
        }
    }

    /// <summary>The server says the contacts changed: the rooms, the contacts and the stranger setting are read again.</summary>
    public async Task ReloadFromPushAsync()
    {
        (bool applied, _) = await _roomList.ReloadAsync(CancellationToken.None).ConfigureAwait(true);
        if (_roomList.IsDisposed)
        {
            return;
        }

        await _contacts.RefreshAsync().ConfigureAwait(true);
        (bool chats, bool inbox) = applied ? this.Answered() : (false, false);
        _list.EndFirstLoad(chats, inbox);

        await _loadStrangerSetting().ConfigureAwait(true);
    }
}
