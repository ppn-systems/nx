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
    internal void ShowConversationList(WorkspaceSection section)
    {
        _opener.MarkFirstLoadDone();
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

        this.ShowConversationList(room.Section);
        if (this.Room.ActiveRoomId != roomId)
        {
            return this.SelectRoomAsync(roomId);
        }

        this.Navigation.IsMobileConversationOpen = true;
        this.ConversationList.Select(roomId);
        return Task.CompletedTask;
    }
}
