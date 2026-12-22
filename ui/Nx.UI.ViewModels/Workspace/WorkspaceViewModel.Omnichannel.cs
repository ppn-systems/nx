// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Pins or unpins an omnichannel conversation for every member of its channel account.</summary>
    [RelayCommand]
    private async Task ToggleConversationPinAsync(Guid roomId)
    {
        if (!this.TryGetMarkerRoom(roomId, out ConversationRoomItem? room))
        {
            return;
        }

        OpStatus status = await _session
            .SetRoomPreferenceAsync(room.RoomId, !room.IsPinned, RoomMuteState.ToWireUnixMs(room, _time.GetUtcNow()), room.IsHidden)
            .ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            this.CustomerInfo.FailOmnichannelAction(status, OmnichannelErrorKind.General);
        }
    }

    /// <summary>Marks an omnichannel conversation unread, or read again, for every member of its channel account.</summary>
    [RelayCommand]
    private async Task ToggleConversationUnreadAsync(Guid roomId)
    {
        if (!this.TryGetMarkerRoom(roomId, out ConversationRoomItem? room))
        {
            return;
        }

        OpStatus status = await _session.SetOmnichannelManualUnreadAsync(room.RoomId, !room.IsMarkedUnread).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            this.CustomerInfo.FailOmnichannelAction(status, OmnichannelErrorKind.General);
        }
    }

    private bool TryGetMarkerRoom(Guid roomId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ConversationRoomItem? room)
    {
        room = _cache.FindRoom(roomId);
        if (room is null)
        {
            return false;
        }

        if (!ThreadMarkerPolicy.Allows(room, this.CustomerInfo.Permissions, _session.IsChannelAccountManager(room.ChannelAccountId)))
        {
            this.CustomerInfo.FailOmnichannelAction(OpStatus.Forbidden, OmnichannelErrorKind.General);
            return false;
        }

        return true;
    }

    /// <summary>Clears the shared manual-unread marker of a room the member just opened, when the member may.</summary>
    private async Task ClearManualUnreadOnOpenAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.IsMarkedUnread && ThreadMarkerPolicy.Allows(room, this.CustomerInfo.Permissions, _session.IsChannelAccountManager(room.ChannelAccountId)))
        {
            _ = await _session.SetOmnichannelManualUnreadAsync(room.RoomId, false, ct).ConfigureAwait(true);
        }
    }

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
