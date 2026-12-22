// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Toggles the right-hand contextual details drawer or pushes full-screen Info on mobile.</summary>
    [RelayCommand]
    private void ToggleDetailsPane()
    {
        if (this.Navigation.IsCompactLayout)
        {
            this.IsMobileToolsOpen = false;
            this.IsMobileQuickRepliesOpen = false;
            this.IsMobileStickerOpen = false;
            this.Room.DetailsDrawer.SubPane = DetailsSubPane.Overview;
            this.Navigation.IsMobileDetailsOpen = !this.Navigation.IsMobileDetailsOpen;
            return;
        }

        this.Navigation.IsDetailsPaneOpen = !this.Navigation.IsDetailsPaneOpen;
    }

    /// <summary>Navigates back to the conversation list on narrow/mobile layouts.</summary>
    [RelayCommand]
    private void BackToConversationList()
    {
        this.Navigation.IsMobileDetailsOpen = false;
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
        this.Navigation.IsMobileConversationOpen = false;

        this.ConversationList.ClearSelection();
    }

    private async Task OpenCreatedGroupAsync(ConversationRoomItem created, CancellationToken ct)
    {
        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(created.RoomId, ct).ConfigureAwait(true);
    }

    /// <summary>Opens or creates a 1-1 direct conversation with <paramref name="peerMemberId"/>.</summary>
    public Task OpenDirectConversationWithMemberAsync(Guid peerMemberId) => this.StartDirectChatAsync(peerMemberId);

    private async Task StartDirectChatAsync(Guid peerMemberId)
    {
        ConversationRoomItem? room = await _session.OpenDirectConversationAsync(peerMemberId).ConfigureAwait(true);
        this.NewDirectChatModal.IsOpen = false;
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

        this.Navigation.ActiveSection = WorkspaceSection.InternalChat;
        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = isStranger;
        this.ConversationList.Labels.ClearFiltersCommand.Execute(null);
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        await this.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
    }
}
