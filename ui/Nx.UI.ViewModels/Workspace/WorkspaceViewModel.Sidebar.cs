// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    /// <summary>Switches between Internal Chat, Omnichannel Inbox, Contacts, and Mobile Me sections.</summary>
    [RelayCommand]
    private async Task SwitchSectionAsync(WorkspaceSection section)
    {
        if (this.Navigation.ActiveSection == section)
        {
            if (this.Navigation.IsCompactLayout && section is WorkspaceSection.InternalChat or WorkspaceSection.Omnichannel)
            {
                this.BackToConversationList();
            }

            return;
        }

        this.Navigation.IsMobileDetailsOpen = false;
        this.IsMobileToolsOpen = false;
        this.IsMobileQuickRepliesOpen = false;
        this.IsMobileStickerOpen = false;
        this.Navigation.IsMobileConversationOpen = false;

        this.Navigation.ActiveSection = section;
        if (section == WorkspaceSection.PersonalMe)
        {
            return;
        }

        this.ConversationList.ActiveFilter = ConversationFilterKind.All;
        this.ConversationList.IsStrangersFilterActive = false;
        this.ConversationList.RebuildFilterTabs();
        this.RefreshConversationList();
        this.ConversationList.MessageSearch.SetQuery(this.ConversationList.SearchQuery);

        if (section == WorkspaceSection.Contacts)
        {
            await this.Contacts.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (this.Navigation.IsCompactLayout)
        {
            this.ConversationList.ClearSelection();

            return;
        }

        if (this.ConversationList.Conversations.Count > 0)
        {
            await this.SelectRoomAsync(this.ConversationList.Conversations[0].RoomId).ConfigureAwait(true);
        }
    }

    /// <summary>Opens a row of the customer channels card; on compact layouts the chat replaces the details screen.</summary>
    private Task OpenCustomerChannelAsync(Guid roomId)
    {
        this.Navigation.IsMobileDetailsOpen = false;
        return this.SelectRoomFromUIAsync(roomId);
    }

    private async Task SelectRoomFromUIAsync(Guid roomId)
    {
        try
        {
            await this.SelectRoomAsync(roomId).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation during room teardown.
        }
    }

    /// <summary>Localized refusal notice while the composer text resolves to more distinct mentions than one message may carry; empty otherwise.</summary>
    public string MentionLimitText => _mentions.LimitText(this.ComposerText, _cache.ActiveMembers, this.Account.MemberId, this.Room.IsGroupOrChannel && !this.Room.IsOmnichannelRoom, _loc);
}
