// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>What the shell needs to show the room a tapped notification points at.</summary>
public sealed partial class WorkspaceViewModel
{
    // Counts what the member asked to see, so that an answer to an older wish is told from one to the newest.
    private int _wishes;

    internal bool HasRoom(Guid roomId) => _cache.FindRoom(roomId) is not null;

    // Unlike switching the section from the bar, this opens no room on the way, so that none is marked read.
    internal void ShowConversationList(WorkspaceSection section, Guid wanted = default)
    {
        _wishes++;
        _opener.MarkFirstLoadDone();
        _sections.CancelPendingOpen();
        _sections.LeaveUnseenRoom();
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
        else if (roomId != Guid.Empty)
        {
            // Only the toast of a customer's task names a conversation the list may not hold.
            return this.OpenCustomerConversationAsync(roomId);
        }

        return this.SelectRoomAsync(roomId);
    }

    // The record of a customer who has no conversation. Without a name, as from a notification, it is first asked whether
    // the member may see them: one who may not is left on the customer list and told nothing about the customer.
    internal async Task ShowCustomerRecordAsync(Guid contactId, string? name = null)
    {
        if (!this.Customers.IsAvailable)
        {
            return;
        }

        int wish = ++_wishes;
        await _sections.SwitchAsync(WorkspaceSection.Crm).ConfigureAwait(true);
        if (name is null)
        {
            ICustomerCareClient client = _session.CustomerCareClient;
            (OpStatus status, string found) = await SessionCallGuard
                .RunAsync(() => client.LoadCustomerNameAsync(contactId), (OpStatus.Unavailable, string.Empty))
                .ConfigureAwait(true);
            if (status != OpStatus.Ok || !this.Navigation.IsCrmSection)
            {
                return;
            }

            name = found.Length == 0 ? _loc.CareCustomerFallback : found;
        }

        if (!_disposed && wish == _wishes)
        {
            this.Customers.Record.Open(contactId, Guid.Empty, name);
        }
    }

    // A customer conversation that may be older than the loaded page: it is asked for, then shown. One that cannot be
    // had is said and nothing is opened, so no empty conversation is ever on screen.
    internal async Task OpenCustomerConversationAsync(Guid roomId)
    {
        int wish = ++_wishes;
        (Guid, WorkspaceSection, bool, Guid) shownBefore = this.WhatIsShown();
        (OpStatus status, ConversationRoomItem? room) = await _session.CustomerConversations.MakeOmnichannelConversationKnownAsync(roomId).ConfigureAwait(true);

        // The member asked for something newer or went elsewhere while the answer was on its way, or the account is gone.
        // A record opening this very conversation behind itself meanwhile is neither.
        (Guid, WorkspaceSection, bool, Guid) shown = this.WhatIsShown();
        if (_disposed || wish != _wishes || (shown != shownBefore && shown != (shownBefore with { Item1 = roomId })))
        {
            return;
        }

        if (room is null)
        {
            string key = status is OpStatus.NotFound or OpStatus.Forbidden ? nameof(LocalizationService.ConversationGoneNotice) : nameof(LocalizationService.ConversationOpenFailedNotice);
            this.ActionBanner.Show(_loc.Get(key));
            return;
        }

        // The session raises it as a changed conversation too, which may not have arrived yet.
        if (_cache.FindRoom(roomId) is null)
        {
            _cache.UpsertRoom(room);
            this.RefreshConversationList();
        }

        await this.ShowRoomAsync(roomId).ConfigureAwait(true);
    }

    private (Guid RoomId, WorkspaceSection Section, bool IsMobileConversationOpen, Guid Record) WhatIsShown()
        => (this.Room.ActiveRoomId, this.Navigation.ActiveSection, this.Navigation.IsMobileConversationOpen, this.Customers.Record.ContactId);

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

        _closer.Leave(closeDetails: wanted == Guid.Empty);
    }
}
