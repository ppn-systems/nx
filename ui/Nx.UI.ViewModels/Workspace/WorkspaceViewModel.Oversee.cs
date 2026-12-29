// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Audited read-only oversee entry (inert unless the account holds the permission).</summary>
    public OverseeViewModel Oversee => field ??= new(_session, _loc, this.ApplyOverseeRooms, this.CloseOverseeRooms, this.ActionBanner);

    // What the listing had to say is over once the member moves on: opens a room or changes the tab.
    private void WireOversee()
    {
        this.Room.PropertyChanged += this.OnOverseeLeftBehind;
        this.ConversationList.PropertyChanged += this.OnOverseeLeftBehind;
        this.Navigation.PropertyChanged += this.OnOverseeLeftBehind;
        this.ConversationList.ConversationPicked += _ => this.Oversee.DismissStatus();
        _cache.RoomList.OverseenGone += this.ForgetOverseenRoom;
    }

    private void OnOverseeLeftBehind(object? sender, PropertyChangedEventArgs e)
    {
        bool left = e.PropertyName switch
        {
            nameof(ActiveRoomViewModel.ActiveRoomId) => this.Room.ActiveRoomId != Guid.Empty,
            nameof(ConversationListViewModel.ActiveFilter) or nameof(WorkspaceNavigationViewModel.ActiveSection) => true,
            _ => false,
        };
        if (left)
        {
            this.Oversee.DismissStatus();
        }
    }

    private void ForgetOverseeListing() => this.Oversee.Forget();

    private void ApplyOverseeRooms(IReadOnlyList<ConversationRoomItem> rooms)
    {
        foreach (ConversationRoomItem room in rooms)
        {
            _cache.UpsertRoom(room);
        }

        this.RefreshConversationList();
    }

    // Every way an overseen row goes, a reload too: what was read of it goes, so that it is read again, and audited.
    private void ForgetOverseenRoom(Guid roomId)
    {
        _cache.RemoveTimeline(roomId);
        _closer.ForgetReadRefusal(roomId);
        if (!_cache.Rooms.Any(static r => r.IsOverseeReadOnly))
        {
            _session.CloseOverseeRooms();
        }
    }

    // The member's own rooms are not touched. An open overseen room is left as a room that was left is.
    private void CloseOverseeRooms()
    {
        Guid[] overseen = [.. _cache.Rooms.Where(static r => r.IsOverseeReadOnly).Select(static r => r.RoomId)];
        if (overseen.Contains(this.Room.ActiveRoomId))
        {
            _closer.Leave(closeDetails: true);
        }

        foreach (Guid roomId in overseen)
        {
            _closer.Forget(roomId);
        }
    }
}
