// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What the shell needs to show the room a tapped notification points at.</summary>
public sealed partial class WorkspaceViewModel
{
    internal bool HasRoom(Guid roomId) => _cache.FindRoom(roomId) is not null;

    // Unlike switching the section from the bar, this opens no room on the way, so that none is marked read.
    internal void ShowConversationList(WorkspaceSection section, Guid wanted = default)
    {
        _opener.MarkFirstLoadDone();
        this.LeaveRoomTheSwitchWouldShow(section, wanted);
        this.Navigation.IsMobileDetailsOpen = false;
        this.MessageComposer.Panels.CloseAll();
        this.Navigation.IsMobileConversationOpen = false;
        this.ConversationList.ClearSelection();

        if (this.Navigation.ActiveSection != section)
        {
            this.Navigation.ActiveSection = section;
            this.ConversationList.ActiveFilter = ConversationFilterKind.All;
            this.ConversationList.IsStrangersFilterActive = false;
            this.ConversationList.RebuildFilterTabs();
            this.ConversationList.RefreshConversationList();
            this.ConversationList.MessageSearch.SetQuery(this.ConversationList.SearchQuery);
        }
    }

    // A room that is already open is only brought on screen: opening it again would replace the composer text.
    internal Task ShowRoomAsync(Guid roomId)
    {
        if (_cache.FindRoom(roomId) is not { } room)
        {
            return Task.CompletedTask;
        }

        this.ShowConversationList(room.Section, roomId);
        if (this.Room.ActiveRoomId != roomId)
        {
            return this.SelectRoomAsync(roomId);
        }

        this.Navigation.IsMobileConversationOpen = true;
        this.ConversationList.Select(roomId);
        return Task.CompletedTask;
    }

    // For the toast: on screen from any section, as a tapped push, and selected also when it is open, which takes the
    // reader to the newest message the toast told of and leaves the composer as it is.
    internal Task ShowAndSelectRoomAsync(Guid roomId)
    {
        if (_cache.FindRoom(roomId) is { } room)
        {
            this.ShowConversationList(room.Section, roomId);
        }

        return this.SelectRoomAsync(roomId);
    }

    // The wide layout shows the open room beside any conversation list, and what is shown is marked read. So before the
    // section changes, the open room is left, unless it is the wanted one or is already on screen in that section.
    private void LeaveRoomTheSwitchWouldShow(WorkspaceSection section, Guid wanted)
    {
        Guid open = this.Room.ActiveRoomId;
        if (this.Navigation.IsCompactLayout || open == Guid.Empty || open == wanted
            || (this.Navigation.ActiveSection == section && _cache.FindRoom(open)?.Section == section))
        {
            return;
        }

        this.MessageComposer.LeaveActiveRoom();
        _closer.CloseActive(closeDetails: wanted == Guid.Empty);
        this.MessageComposer.Drafts.Restore(Guid.Empty);
    }
}
