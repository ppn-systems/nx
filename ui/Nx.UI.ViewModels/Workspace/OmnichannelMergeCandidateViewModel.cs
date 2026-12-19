// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>One customer the agent may fold into the open customer: name, channel badge and conversation count.</summary>
public sealed partial class OmnichannelMergeCandidateViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="OmnichannelMergeCandidateViewModel"/>.</summary>
    public OmnichannelMergeCandidateViewModel(Guid contactId, string displayName, ExternalChannelKind channel, int conversationCount, bool isSameAccount, string countText)
    {
        this.ContactId = contactId;
        this.DisplayName = displayName;
        this.Channel = channel;
        this.ConversationCount = conversationCount;
        this.IsSameAccount = isSameAccount;
        this.CountText = countText;
        this.ChannelBadgeText = channel == ExternalChannelKind.ZaloPersonal ? "Zalo" : channel == ExternalChannelKind.FacebookMessenger ? "Messenger" : string.Empty;
    }

    /// <summary>Customer contact identifier.</summary>
    public Guid ContactId { get; }

    /// <summary>Customer display name.</summary>
    public string DisplayName { get; }

    /// <summary>Channel of the customer's first loaded conversation.</summary>
    public ExternalChannelKind Channel { get; }

    /// <summary>Short channel badge text.</summary>
    public string ChannelBadgeText { get; }

    /// <summary>Number of loaded conversations of this customer.</summary>
    public int ConversationCount { get; }

    /// <summary>Localized "{n} conversations" text.</summary>
    public string CountText { get; }

    /// <summary>True when the customer has a conversation on the same channel account as the open customer.</summary>
    public bool IsSameAccount { get; }

    /// <summary>True when the agent picked this customer for the merge.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
