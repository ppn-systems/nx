// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;

/// <summary>One linked conversation of the customer channels card.</summary>
public sealed partial class CustomerChannelRowViewModel : ObservableObject
{
    internal CustomerChannelRowViewModel(Guid roomId, string channelBadgeText)
    {
        this.RoomId = roomId;
        this.ChannelBadgeText = channelBadgeText;
    }

    /// <summary>Conversation behind the row.</summary>
    public Guid RoomId { get; }

    /// <summary>Badge that selects the channel logo.</summary>
    public string ChannelBadgeText { get; }

    /// <summary>Localized channel name.</summary>
    [ObservableProperty]
    public partial string ChannelName { get; set; } = string.Empty;

    /// <summary>Short time of the latest activity.</summary>
    [ObservableProperty]
    public partial string LastActivityText { get; set; } = string.Empty;

    /// <summary>Unread badge; empty when there is nothing unread.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    public partial string UnreadBadgeText { get; set; } = string.Empty;

    /// <summary>True when the conversation has unread messages.</summary>
    public bool HasUnread => this.UnreadBadgeText.Length > 0;

    /// <summary>True for the conversation that is open now.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Localized "viewing" marker of the open row.</summary>
    [ObservableProperty]
    public partial string ViewingText { get; set; } = string.Empty;

    /// <summary>Screen reader name of the row.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;
}
