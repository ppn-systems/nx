// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private readonly List<AddMemberCandidateViewModel> _allNewGroupCandidates = [];

    /// <summary>Toggles the right-hand contextual details drawer or pushes full-screen Info on mobile.</summary>
    [RelayCommand]
    private void ToggleDetailsPane()
    {
        if (this.IsCompactLayout)
        {
            this.IsMobileToolsOpen = false;
            this.IsMobileQuickRepliesOpen = false;
            this.IsMobileStickerOpen = false;
            this.ActiveDetailsSubPane = DetailsSubPane.Overview;
            this.IsMobileDetailsOpen = !this.IsMobileDetailsOpen;
            return;
        }

        this.IsDetailsPaneOpen = !this.IsDetailsPaneOpen;
    }

    /// <summary>Navigates back to the conversation list on narrow/mobile layouts.</summary>
    [RelayCommand]
    private void BackToConversationList()
    {
        this.IsMobileDetailsOpen = false;
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
        this.IsMobileConversationOpen = false;

        _suppressSelectionCallback = true;
        try
        {
            this.SelectedConversation = null;
        }
        finally
        {
            _suppressSelectionCallback = false;
        }
    }

    /// <summary>Opens the Create Group modal overlay and loads organization colleagues to invite.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenCreateChannelAsync(CancellationToken ct = default)
    {
        this.NewChannelName = string.Empty;
        this.NewChannelTopic = string.Empty;
        this.NewGroupAvatarBytes = null;
        _newGroupAvatarFile = null;
        this.NewGroupMemberSearchQuery = string.Empty;
        this.IsCreateChannelOpen = true;

        Guid? preselectedPeer = _preselectedPeerForNewGroup;
        _preselectedPeerForNewGroup = null;

        List<AddMemberCandidateViewModel> loaded = await MemberDirectoryPicker
            .LoadCandidatesAsync(
                _session,
                this.Account.MemberId,
                alreadyJoinedIds: null,
                preselectedPeer,
                string.Empty,
                static () => { },
                ct)
            .ConfigureAwait(true);

        _allNewGroupCandidates.Clear();
        _allNewGroupCandidates.AddRange(loaded);

        this.FilterNewGroupMemberCandidates();
    }

    /// <summary>Picks a custom group avatar image inside the Create Group modal.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickNewGroupAvatarAsync(CancellationToken ct)
    {
        PickedMediaFile? file = await _filePickerService.PickImageAsync(ct).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        _newGroupAvatarFile = file;
        this.NewGroupAvatarBytes = file.Data;
    }

    partial void OnNewGroupMemberSearchQueryChanged(string value)
    {
        _ = value;
        this.FilterNewGroupMemberCandidates();
    }

    private void FilterNewGroupMemberCandidates()
        => this.NewGroupMemberCandidates.ReplaceAll(
            MemberDirectoryPicker.FilterCandidates(_allNewGroupCandidates, this.NewGroupMemberSearchQuery));

    /// <summary>Closes the Create Channel modal overlay.</summary>
    [RelayCommand]
    private void CloseCreateChannel()
    {
        _newGroupAvatarFile = null;
        this.IsCreateChannelOpen = false;
    }

    /// <summary>Creates a new invite-only group with selected members and optional avatar, then navigates into it.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CreateChannelAsync(CancellationToken ct)
    {
        string trimmedName = (this.NewChannelName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return;
        }

        string trimmedTopic = (this.NewChannelTopic ?? string.Empty).Trim();
        List<Guid> initialMemberIds = [];
        for (int i = 0; i < _allNewGroupCandidates.Count; i++)
        {
            if (_allNewGroupCandidates[i].IsSelected)
            {
                initialMemberIds.Add(_allNewGroupCandidates[i].MemberId);
            }
        }

        ConversationRoomItem created = await _session
            .CreateChannelAsync(trimmedName, trimmedTopic, isPrivate: true, initialMemberIds, ct)
            .ConfigureAwait(true);

        if (_newGroupAvatarFile is { } avatarFile)
        {
            _newGroupAvatarFile = null;
            (Contracts.Common.OpStatus uploadStatus, Guid avatarObjectId) = await _session
                .UploadRoomAvatarAsync(created.RoomId, avatarFile, ct)
                .ConfigureAwait(true);
            if (uploadStatus == Contracts.Common.OpStatus.Ok && avatarObjectId != Guid.Empty)
            {
                _ = await _session
                    .UpdateRoomProfileAsync(created.RoomId, trimmedName, trimmedTopic, avatarObjectId, ct)
                    .ConfigureAwait(true);
                created = created with
                {
                    AvatarObjectId = avatarObjectId,
                    AvatarBytes = avatarFile.Data,
                };
            }
        }

        _cache.InsertRoom(0, created);
        this.IsCreateChannelOpen = false;
        this.ActiveSection = WorkspaceSection.InternalChat;
        this.ActiveFilter = ConversationFilterKind.All;
        this.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(created.RoomId, ct).ConfigureAwait(true);
    }

    /// <summary>Marks all unread conversations in the active section as read up to their latest sequence.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task MarkAllConversationsReadAsync(CancellationToken ct)
    {
        for (int i = 0; i < _cache.Rooms.Count; i++)
        {
            ConversationRoomItem room = _cache.Rooms[i];
            if (room.Section != this.ActiveSection || (room.UnreadCount <= 0 && room.MentionCount <= 0))
            {
                continue;
            }

            if (room.LastSeq > room.LastReadSeq)
            {
                await _session.MarkReadAsync(room.RoomId, room.LastSeq, ct).ConfigureAwait(true);
            }

            _ = _cache.UpdateRoomReadState(
                room.RoomId,
                Math.Max(room.LastReadSeq, room.LastSeq),
                0);
        }

        this.RefreshConversationList();
        _onBadgeCountsChanged?.Invoke();
    }

    /// <summary>Opens the New 1-1 Direct Chat colleague picker modal and loads the active directory.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenNewDirectChatAsync(CancellationToken ct)
    {
        this.NewDirectChatSearchQuery = string.Empty;
        this.FriendRequestGreeting = _loc.Format("ContactsDefaultGreetingFormat", this.Account.DisplayName);
        this.IsNewDirectChatOpen = true;

        List<ConversationMemberItem> loaded = await MemberDirectoryPicker
            .LoadColleaguesAsync(_session, this.Account.MemberId, ct)
            .ConfigureAwait(true);

        _allDirectoryColleagues.Clear();
        _allDirectoryColleagues.AddRange(loaded);

        this.RefreshDirectoryColleagues();
    }

    /// <summary>Closes the New 1-1 Direct Chat modal.</summary>
    [RelayCommand]
    private void CloseNewDirectChat() => this.IsNewDirectChatOpen = false;

    partial void OnNewDirectChatSearchQueryChanged(string value)
    {
        _ = value;
        this.RefreshDirectoryColleagues();
    }

    private void RefreshDirectoryColleagues()
    {
        List<DirectoryMemberItemViewModel> filtered = MemberDirectoryPicker.FilterColleagues(
            _allDirectoryColleagues,
            this.NewDirectChatSearchQuery,
            this.StartDirectChatAsync,
            this.Contacts.GetRelationship,
            _loc,
            id => this.SendFriendRequestToPeerAsync(id, this.FriendRequestGreeting, "directory"),
            async reqId =>
            {
                if (await _session.RespondFriendRequestAsync(reqId, true).ConfigureAwait(true) == Contracts.Common.OpStatus.Ok)
                {
                    await this.Contacts.RefreshAsync().ConfigureAwait(true);
                }
            },
            async reqId =>
            {
                if (await _session.CancelFriendRequestAsync(reqId).ConfigureAwait(true) == Contracts.Common.OpStatus.Ok)
                {
                    await this.Contacts.RefreshAsync().ConfigureAwait(true);
                }
            });

        this.DirectoryColleagues.ReplaceAll(filtered);
        this.HasNoDirectoryColleagues = filtered.Count == 0;
    }

    /// <summary>Opens or creates a 1-1 direct conversation with <paramref name="peerMemberId"/>.</summary>
    public Task OpenDirectConversationWithMemberAsync(Guid peerMemberId) => this.StartDirectChatAsync(peerMemberId);

    private async Task StartDirectChatAsync(Guid peerMemberId)
    {
        ConversationRoomItem? room = await _session.OpenDirectConversationAsync(peerMemberId).ConfigureAwait(true);
        this.IsNewDirectChatOpen = false;
        if (room is null)
        {
            return;
        }

        bool isStranger = room.PeerMemberId != Guid.Empty && !this.Contacts.IsFriend(room.PeerMemberId);
        room = room with { IsStranger = isStranger };

        if (_cache.FindRoom(room.RoomId) is null)
        {
            _cache.InsertRoom(0, room);
        }

        this.ActiveSection = WorkspaceSection.InternalChat;
        this.ActiveFilter = ConversationFilterKind.All;
        this.IsStrangersFilterActive = isStranger;
        this.Labels.ClearFiltersCommand.Execute(null);
        this.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
    }
}
