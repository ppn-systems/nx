// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>One customer in care as a row. A row is changed in place, so the list keeps its scroll and selection.</summary>
public sealed partial class CustomerRowViewModel : ObservableObject
{
    internal CustomerRowViewModel(CustomerListEntry entry, string channelBadgeText)
    {
        this.ContactId = entry.Key.ContactId;
        this.ChannelBadgeText = channelBadgeText;
        this.Take(entry);
    }

    /// <summary>Customer.</summary>
    public Guid ContactId { get; }

    internal CustomerListKey Key { get; private set; } = null!;

    internal Guid ConversationId { get; private set; }

    internal ChannelKind Channel { get; private set; }

    internal IReadOnlyList<Guid> AssigneeIds { get; private set; } = [];

    internal bool ListedForMyTask { get; set; }

    internal CustomerDeal? Deal { get; set; }

    // Still on screen for a moment, of an older question: nothing acts on it.
    internal bool IsOld { get; set; }

    // The list or the column the row stands in.
    internal CustomerColumnViewModel? Bucket { get; set; }

    /// <summary>True when the record beside the rows is this customer's.</summary>
    [ObservableProperty]
    public partial bool IsRecordOpen { get; set; }

    internal CustomerTask? NextTask { get; set; }

    /// <summary>Name of the customer.</summary>
    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>Initials for the picture.</summary>
    [ObservableProperty]
    public partial string Initials { get; private set; } = string.Empty;

    /// <summary>Colour of the initials, as the inbox picks it.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; private set; }

    /// <summary>Picture of the customer, when the app holds it.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Channel mark.</summary>
    [ObservableProperty]
    public partial string ChannelBadgeText { get; set; }

    /// <summary>Name of the stage; empty without an open deal.</summary>
    [ObservableProperty]
    public partial string StageCaption { get; set; } = string.Empty;

    /// <summary>The pipeline, when <see cref="StageCaption"/> says it too; empty otherwise.</summary>
    [ObservableProperty]
    public partial string PipelineName { get; set; } = string.Empty;

    /// <summary>The step alone.</summary>
    [ObservableProperty]
    public partial string StageName { get; set; } = string.Empty;

    /// <summary>Colour of the stage.</summary>
    [ObservableProperty]
    public partial uint StageColorArgb { get; set; }

    /// <summary>True when there is a stage to show.</summary>
    [ObservableProperty]
    public partial bool HasStage { get; set; }

    /// <summary>The next task and its time, or that there is none.</summary>
    [ObservableProperty]
    public partial string TaskText { get; set; } = string.Empty;

    /// <summary>True when the task is past its time.</summary>
    [ObservableProperty]
    public partial bool IsOverdue { get; set; }

    /// <summary>True when there is an open task the member may finish or move.</summary>
    [ObservableProperty]
    public partial bool HasActions { get; set; }

    /// <summary>Initials of the assigned colleague.</summary>
    [ObservableProperty]
    public partial string AssigneeInitials { get; set; } = string.Empty;

    /// <summary>Colour of the assigned colleague.</summary>
    [ObservableProperty]
    public partial int AssigneeColorIndex { get; set; }

    /// <summary>True when the conversation is assigned to a colleague and not to the reader.</summary>
    [ObservableProperty]
    public partial bool HasAssignee { get; set; }

    /// <summary>What a screen reader says for the row.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;

    /// <summary>Takes what the server listed.</summary>
    internal void Take(CustomerListEntry entry)
    {
        this.Key = entry.Key;
        this.ConversationId = entry.ConversationId;
        this.Channel = entry.Channel;
        this.AssigneeIds = [.. entry.AssigneeIds];
        this.Deal = entry.Deal;
        this.NextTask = entry.Task;
        this.Name = entry.Name;
        this.Initials = VietnameseTextFolder.ExtractInitials(entry.Name);
        this.ColorIndex = AvatarPalette.FromId(entry.ConversationId == Guid.Empty ? entry.Key.ContactId : entry.ConversationId);
    }

    internal void ApplyDeal(CustomerDeal deal)
    {
        bool same = this.Deal?.DealId == deal.DealId;
        if (same && deal.Version < this.Deal!.Version)
        {
            return;
        }

        if (deal.Outcome == DealOutcome.Open)
        {
            this.Deal = deal;
        }
        else if (same)
        {
            this.Deal = null;
        }
    }

    internal bool IsAssignedTo(Guid memberId) => this.AssigneeIds.Contains(memberId);
}
