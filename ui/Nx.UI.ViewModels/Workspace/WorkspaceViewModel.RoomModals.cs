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
    [RelayCommand]
    private async Task HeaderEditOrProfileAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.Room.ActiveRoomId);
        if (room is null)
        {
            return;
        }

        if (this.Room.IsOmnichannelRoom)
        {
            this.CustomerInfo.BeginEditCustomerInfo();
            return;
        }

        if (!this.Room.IsGroupOrChannel && room.PeerMemberId != Guid.Empty)
        {
            await this.Room.OpenMemberProfileAsync(room.PeerMemberId).ConfigureAwait(true);
            return;
        }

        if (this.Room.CanEditActiveRoomInfo)
        {
            this.Room.EditRoomProfileModal.Open(room, this.Room.ActiveRoomAvatarBytes, this.Room.ActiveRoomInitials, this.Room.ActiveRoomColorIndex);
        }
    }

    [RelayCommand]
    private Task CreateGroupWithPeerAsync()
    {
        Guid? peer = _cache.FindRoom(this.Room.ActiveRoomId) is { PeerMemberId: Guid peerId } && peerId != Guid.Empty ? peerId : null;
        return this.CreateGroupModal.OpenWithPreselectedAsync(peer, CancellationToken.None);
    }

    /// <summary>Audited read-only oversee entry (inert unless the account holds the permission).</summary>
    public OverseeViewModel Oversee => field ??= new(_session, _loc, this.ApplyOverseeRooms, id => this.SelectRoomAsync(id));
}
