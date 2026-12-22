// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private void OnSessionOmnichannelConversationChanged(ConversationRoomItem room)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _cache.UpsertRoom(room);
            this.RefreshConversationList();
            if (room.RoomId == this.Room.ActiveRoomId)
            {
                this.Room.ApplyMarkers(room);
                if (!this.CustomerInfo.IsEditingCustomerInfo)
                {
                    this.Room.ActiveRoomTitle = room.Title;
                    this.Room.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
                    this.CustomerInfo.DetailsCustomerHandle = room.CustomerHandle;
                }

                this.CustomerInfo.OmnichannelAssignment.Apply(room);
            }
        });

    private void OnSessionChannelAccountNoticesChanged(IReadOnlyList<ChannelAccountNoticeItem> notices)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.CustomerInfo.ApplyChannelAccountNotices(notices);
            }
        });

    private void ApplyUpdatedQuickReplies(IReadOnlyList<QuickReplyTemplate> updated)
    {
        _cache.ReplaceQuickReplies(updated);
        this.DrawerQuickReplies.ReplaceAll(updated);
        this.QuickReplyLibrary.Rebuild(updated);
        this.UpdateSuggestions(this.ComposerText);
    }

    private void OnSessionQuickRepliesChanged(IReadOnlyList<QuickReplyTemplate> replies)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ApplyUpdatedQuickReplies(replies);
            }
        });

    private void OnSessionOmnichannelPermissionsChanged(OmnichannelPermissionSet permissions)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.CustomerInfo.ApplyOmnichannelPermissions(permissions);
            }
        });
}
