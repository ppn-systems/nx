// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>
/// "Customer channels" card of the omnichannel details pane: the open conversation and the other loaded conversations
/// of the same customer contact. It reads only the rooms the server already let this member see.
/// </summary>
public sealed partial class CustomerChannelsViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IActiveRoomContext _room;
    private readonly Func<IReadOnlyList<ConversationRoomItem>> _rooms;
    private readonly Func<bool> _canMerge;
    private readonly Func<Guid, Task> _openRoom;

    /// <summary>Creates the card over the active room and the loaded conversations.</summary>
    public CustomerChannelsViewModel(
        LocalizationService localization,
        TimeProvider time,
        IActiveRoomContext room,
        Func<IReadOnlyList<ConversationRoomItem>> rooms,
        Func<bool> canMerge,
        Func<Guid, Task> openRoom)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(canMerge);
        ArgumentNullException.ThrowIfNull(openRoom);
        _loc = localization;
        _time = time;
        _room = room;
        _rooms = rooms;
        _canMerge = canMerge;
        _openRoom = openRoom;
    }

    /// <summary>The open conversation first, then the others by latest activity.</summary>
    public ObservableRangeList<CustomerChannelRowViewModel> Rows { get; } = [];

    /// <summary>True when the customer has one channel and this member may link more.</summary>
    [ObservableProperty]
    public partial bool ShowLinkHint { get; set; }

    /// <summary>Re-reads the rows from the loaded rooms, keeping the row objects of rooms that stay.</summary>
    public void Refresh()
    {
        ConversationRoomItem? current = _room.ActiveRoom is { Section: WorkspaceSection.Omnichannel } open ? open : null;

        // A group or a room without a contact is never linked: matching the empty id would mix customers.
        bool linkable = current is { IsGroup: false } && current.ChannelContactId != Guid.Empty;
        List<ConversationRoomItem> linked = [];
        if (current is not null)
        {
            linked.Add(current);
            if (linkable)
            {
                linked.AddRange(_rooms()
                    .Where(r => r.RoomId != current.RoomId
                        && r.Section == WorkspaceSection.Omnichannel
                        && !r.IsGroup
                        && r.ChannelContactId == current.ChannelContactId)
                    .OrderByDescending(static r => r.LastActivityAtUtc));
            }
        }

        DateTimeOffset now = _time.GetUtcNow();
        Dictionary<Guid, CustomerChannelRowViewModel> existing = this.Rows.ToDictionary(static r => r.RoomId);
        List<CustomerChannelRowViewModel> rows = new(linked.Count);
        foreach (ConversationRoomItem room in linked)
        {
            ChannelPresentation channel = ChannelPresentationTable.For(room.ExternalChannel);
            CustomerChannelRowViewModel row = existing.GetValueOrDefault(room.RoomId) ?? new(room.RoomId, channel.BadgeText);
            row.ChannelName = channel.NameKey.Length == 0 ? string.Empty : _loc.Get(channel.NameKey);
            row.LastActivityText = RelativeTimeFormatter.FormatShort(room.LastActivityAtUtc, now, _loc);
            row.UnreadBadgeText = room.UnreadCount > 0 ? BadgeTextFormatter.FormatUnread(room.UnreadCount) : string.Empty;
            row.IsOpen = room.RoomId == current!.RoomId;
            row.ViewingText = _loc.DetailsCustomerChannelsViewing;

            List<string> spoken = [row.ChannelName, row.LastActivityText];
            if (row.HasUnread)
            {
                spoken.Add(string.Format(CultureInfo.CurrentCulture, _loc.DetailsCustomerChannelsUnread, row.UnreadBadgeText));
            }

            if (row.IsOpen)
            {
                spoken.Add(row.ViewingText);
            }

            row.AccessibleName = string.Join(", ", spoken);
            rows.Add(row);
        }

        this.Rows.SynchronizeTo(rows);
        this.ShowLinkHint = linkable && rows.Count == 1 && _canMerge();
    }

    [RelayCommand]
    private Task OpenAsync(CustomerChannelRowViewModel? row)
        => row is null || row.IsOpen ? Task.CompletedTask : _openRoom(row.RoomId);
}
