// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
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
        this.MessageTimeline.RebuildTimeline(updated);
    }

    private void ApplyRoomHistoryCleared(ConversationRoomItem room)
    {
        _cache.SetRoomMessages(room.RoomId, []);
        this.MessageTimeline.RebuildTimeline(room);
        this.MessageTimeline.SharedMedia.Rebuild(room.RoomId);
    }

    private async Task RemoveActiveRoomFromListAsync(Guid roomId)
    {
        _cache.RemoveRoom(roomId);
        this.RefreshConversationList();
        if (this.ConversationList.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
        else
        {
            this.Room.ActiveRoomId = Guid.Empty;
            this.Room.GroupParticipants.SetConversation(Guid.Empty, false);
            this.MessageTimeline.History.SetRoom(null);
            this.MessageComposer.ChannelMentionPicker.SetConversation(Guid.Empty);
            this.MessageTimeline.TimelineEntries.Clear();
        }
    }
}
