// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

/// <summary>One customer the agent may fold into the open customer: name, channel badge and conversation count text.</summary>
public sealed partial class OmnichannelMergeCandidateViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="OmnichannelMergeCandidateViewModel"/>.</summary>
    public OmnichannelMergeCandidateViewModel(Guid contactId, string displayName, string channelName, bool isSameAccount, string countText)
    {
        this.ContactId = contactId;
        this.DisplayName = displayName;
        this.IsSameAccount = isSameAccount;
        this.CountText = countText;
        this.ChannelBadgeText = channelName;
    }

    /// <summary>Customer contact identifier.</summary>
    public Guid ContactId { get; }

    /// <summary>Customer display name.</summary>
    public string DisplayName { get; }

    /// <summary>Short channel badge text.</summary>
    public string ChannelBadgeText { get; }

    /// <summary>Localized "{n} conversations" text.</summary>
    public string CountText { get; }

    /// <summary>True when the customer has a conversation on the same channel account as the open customer.</summary>
    public bool IsSameAccount { get; }

    /// <summary>True when the agent picked this customer for the merge.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
