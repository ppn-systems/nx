// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One customer of the book. A row is changed in place, so the table keeps its scroll and its order.</summary>
public sealed partial class CustomerBookRowViewModel : ObservableObject
{
    internal CustomerBookRowViewModel(CustomerBookRow data, CustomerBookKey? page)
    {
        this.Data = data;
        this.Page = page;
        this.ContactId = data.ContactId;
    }

    /// <summary>Customer.</summary>
    public Guid ContactId { get; }

    // What the server listed, with what was pushed since.
    internal CustomerBookRow Data { get; set; }

    // What the page the row came in was asked after; the first page has none.
    internal CustomerBookKey? Page { get; set; }

    // Still on screen for a moment, of an older question: nothing acts on it.
    internal bool IsOld { get; set; }

    /// <summary>Name of the customer.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Initials for the picture.</summary>
    [ObservableProperty]
    public partial string Initials { get; set; } = string.Empty;

    /// <summary>Colour of the initials.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; set; }

    /// <summary>Picture of the customer, when the app holds it.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Channel mark.</summary>
    [ObservableProperty]
    public partial string ChannelBadgeText { get; set; } = string.Empty;

    /// <summary>Phone with its last digits only.</summary>
    [ObservableProperty]
    public partial string Phone { get; set; } = string.Empty;

    /// <summary>Name of the stage; empty without an open deal.</summary>
    [ObservableProperty]
    public partial string StageCaption { get; set; } = string.Empty;

    /// <summary>Colour of the stage.</summary>
    [ObservableProperty]
    public partial uint StageColorArgb { get; set; }

    /// <summary>True when there is a stage to show.</summary>
    [ObservableProperty]
    public partial bool HasStage { get; set; }

    /// <summary>Names of the tags.</summary>
    [ObservableProperty]
    public partial string TagsText { get; set; } = string.Empty;

    /// <summary>Who is in charge, and how many more.</summary>
    [ObservableProperty]
    public partial string PersonText { get; set; } = string.Empty;

    /// <summary>How many times the customer bought; empty when never.</summary>
    [ObservableProperty]
    public partial string BoughtText { get; set; } = string.Empty;

    /// <summary>Day of the last purchase.</summary>
    [ObservableProperty]
    public partial string LastPurchaseText { get; set; } = string.Empty;

    /// <summary>Time of the last message.</summary>
    [ObservableProperty]
    public partial string LastMessageText { get; set; } = string.Empty;

    /// <summary>Step and person in one line, for a phone.</summary>
    [ObservableProperty]
    public partial string SecondLine { get; set; } = string.Empty;

    /// <summary>True when the record beside the table is this customer's.</summary>
    [ObservableProperty]
    public partial bool IsRecordOpen { get; set; }

    /// <summary>What a screen reader says for the row; it holds no phone number.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;

    internal void TakeName(string name)
    {
        this.Name = name;
        this.Initials = VietnameseTextFolder.ExtractInitials(name);
        this.ColorIndex = AvatarPalette.FromId(this.Data.ConversationId == Guid.Empty ? this.ContactId : this.Data.ConversationId);
    }
}
