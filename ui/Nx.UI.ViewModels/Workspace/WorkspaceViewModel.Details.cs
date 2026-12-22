// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>True when hidden conversations are visible in the sidebar.</summary>
    [ObservableProperty]
    public partial bool ShowHiddenConversations { get; set; }

    partial void OnShowHiddenConversationsChanged(bool value)
    {
        _ = value;
        this.RefreshConversationList();
    }

    [RelayCommand]
    private void ToggleShowHiddenConversations()
        => this.ShowHiddenConversations = !this.ShowHiddenConversations;

    [RelayCommand]
    private async Task OpenMutualGroupAsync(Guid roomId)
    {
        if (roomId != Guid.Empty)
        {
            await this.SelectRoomAsync(roomId).ConfigureAwait(true);
        }
    }

    private void ApplyRoomManagementSaved(ConversationRoomItem updated)
    {
        _cache.UpdateRoom(updated);
        this.RebuildTimeline(updated);
    }

    private void ApplyRoomHistoryCleared(ConversationRoomItem room)
    {
        _cache.SetRoomMessages(room.RoomId, []);
        this.RebuildTimeline(room);
        this.SharedMedia.Rebuild(room.RoomId);
    }

    private async Task RemoveActiveRoomFromListAsync(Guid roomId)
    {
        _cache.RemoveRoom(roomId);
        this.RefreshConversationList();
        if (this.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.Conversations[0].RoomId).ConfigureAwait(true);
        }
        else
        {
            this.Room.ActiveRoomId = Guid.Empty;
            this.Room.GroupParticipants.SetConversation(Guid.Empty, false);
            this.History.SetRoom(null);
            this.ChannelMentionPicker.SetConversation(Guid.Empty);
            this.TimelineEntries.Clear();
        }
    }
}
