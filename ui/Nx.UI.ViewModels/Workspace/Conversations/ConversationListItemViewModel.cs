// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// Conversation row in the virtualized sidebar list.
/// </summary>
public sealed partial class ConversationListItemViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="ConversationListItemViewModel"/>.</summary>
    public ConversationListItemViewModel(
        Guid roomId,
        ConversationKind kind,
        ChannelKind? externalChannel,
        string title,
        string avatarInitials,
        int avatarColorIndex,
        bool isPinned,
        bool isOverseeReadOnly,
        string timestampText,
        string previewPrefix,
        string previewText,
        string draftPreviewText,
        int unreadCount,
        int mentionCount)
    {
        this.RoomId = roomId;
        this.Kind = kind;
        this.Title = title;
        this.AvatarInitials = avatarInitials;
        this.AvatarColorIndex = avatarColorIndex;
        this.ChannelBadgeText = ChannelBadge(externalChannel);
        this.IsPinned = isPinned;
        this.IsOverseeReadOnly = isOverseeReadOnly;
        this.TimestampText = timestampText;
        this.PreviewPrefix = previewPrefix;
        this.PreviewText = previewText;
        this.DraftPreviewText = draftPreviewText;
        this.UnreadCount = unreadCount;
        this.MentionCount = mentionCount;
    }

    /// <summary>Room identifier.</summary>
    public Guid RoomId { get; }

    /// <summary>Avatar object identifier (<see cref="Guid.Empty"/> when the room has no avatar).</summary>
    public Guid AvatarObjectId { get; init; }

    /// <summary>Avatar image bytes loaded from the media cache; initials render until set.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Conversation kind.</summary>
    public ConversationKind Kind { get; }

    /// <summary>Display title.</summary>
    public string Title { get; }

    /// <summary>Avatar initials.</summary>
    public string AvatarInitials { get; }

    /// <summary>Avatar color palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; }

    /// <summary>Single-letter channel badge (<c>Z</c> or <c>M</c>).</summary>
    public string ChannelBadgeText { get; }

    /// <summary>Localized badge of the managed organization unit kind; empty for ordinary rooms.</summary>
    public string UnitBadgeText { get; init; } = string.Empty;

    /// <summary>True when the room is the managed room of an organization unit.</summary>
    public bool HasUnitBadge => this.UnitBadgeText.Length > 0;

    /// <summary>Whether this conversation is pinned.</summary>
    public bool IsPinned { get; }

    /// <summary>Whether this room is in audited read-only oversee mode.</summary>
    public bool IsOverseeReadOnly { get; }

    /// <summary>Short activity timestamp.</summary>
    [ObservableProperty]
    public partial string TimestampText { get; set; }

    /// <summary>Sender prefix on preview (<c>You: </c>, <c>Alice: </c>).</summary>
    [ObservableProperty]
    public partial string PreviewPrefix { get; set; }

    /// <summary>Preview snippet.</summary>
    [ObservableProperty]
    public partial string PreviewText { get; set; }

    /// <summary>Saved unsent draft snippet when another room is active.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDraft))]
    public partial string DraftPreviewText { get; set; }

    /// <summary>True when a non-empty unsent draft exists for this room.</summary>
    public bool HasDraft => !string.IsNullOrWhiteSpace(this.DraftPreviewText);

    /// <summary>Unread message count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnreadBadgeText))]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    [NotifyPropertyChangedFor(nameof(ShowsUnreadDot))]
    [NotifyPropertyChangedFor(nameof(IsUnread))]
    public partial int UnreadCount { get; set; }

    /// <summary>Direct mention count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMention))]
    public partial int MentionCount { get; set; }

    /// <summary>Formatted unread badge (<c>99+</c> cap).</summary>
    public string UnreadBadgeText => BadgeTextFormatter.FormatUnread(this.UnreadCount);

    /// <summary>True when unread messages exist.</summary>
    public bool HasUnread => this.UnreadCount > 0;

    /// <summary>True when notifications are muted for the conversation (mute icon).</summary>
    [ObservableProperty]
    public partial bool IsMuted { get; set; }

    /// <summary>Says until when the conversation is muted: the tooltip and the accessible name of the mute icon.</summary>
    [ObservableProperty]
    public partial string MuteText { get; set; } = string.Empty;

    /// <summary>True when the conversation is manually marked unread.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsUnreadDot))]
    [NotifyPropertyChangedFor(nameof(IsUnread))]
    public partial bool IsMarkedUnread { get; set; }

    /// <summary>True when the row has something unread: its title and preview stand out.</summary>
    public bool IsUnread => this.HasUnread || this.IsMarkedUnread;

    /// <summary>True when the unread dot shows: a manual marker without a numeric badge.</summary>
    public bool ShowsUnreadDot => this.IsMarkedUnread && !this.HasUnread;

    /// <summary>True when the platform supports pin, mute and manual-unread markers for this row (context menu).</summary>
    public bool OffersMarkers { get; init; }

    /// <summary>True when direct mentions exist.</summary>
    public bool HasMention => this.MentionCount > 0;

    /// <summary>True when this conversation has at least one personal label.</summary>
    [ObservableProperty]
    public partial bool HasPrimaryLabel { get; set; }

    /// <summary>Color index (<c>0..7</c>) of the primary personal label.</summary>
    [ObservableProperty]
    public partial int PrimaryLabelColorIndex { get; set; }

    /// <summary>True when the customer's open deal stands on a known step; the row shows a dot in its colour.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMarks))]
    public partial bool HasStage { get; set; }

    /// <summary>Colour of the step.</summary>
    [ObservableProperty]
    public partial uint StageColorArgb { get; set; }

    /// <summary>Names the step for the tooltip and a screen reader.</summary>
    [ObservableProperty]
    public partial string StageText { get; set; } = string.Empty;

    /// <summary>True when the customer's task is due today or overdue; the row shows a bell.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMarks))]
    public partial bool HasTaskBell { get; set; }

    /// <summary>True when the task is overdue; the bell is red.</summary>
    [ObservableProperty]
    public partial bool IsTaskOverdue { get; set; }

    /// <summary>Says when the task is due, for the tooltip and a screen reader.</summary>
    [ObservableProperty]
    public partial string TaskDueText { get; set; } = string.Empty;

    /// <summary>Name of the step, written on the third line of a phone's row.</summary>
    [ObservableProperty]
    public partial string StageName { get; set; } = string.Empty;

    /// <summary>When the task is due, written on the third line of a phone's row.</summary>
    [ObservableProperty]
    public partial string TaskDueLine { get; set; } = string.Empty;

    /// <summary>True when the row has a step or a due task.</summary>
    public bool HasMarks => this.HasStage || this.HasTaskBell;

    /// <summary>True for a group conversation; the row shows a neutral group icon.</summary>
    public bool IsGroup { get; init; }

    internal bool HasSameImmutableShape(ConversationRoomItem room, string unitBadgeText)
    {
        return this.Kind == room.Kind
            && string.Equals(this.Title, room.Title, StringComparison.Ordinal)
            && this.AvatarColorIndex == room.AvatarColorIndex
            && this.IsPinned == room.IsPinned
            && this.IsOverseeReadOnly == room.IsOverseeReadOnly
            && this.IsGroup == room.IsGroup
            && this.OffersMarkers == ThreadMarkerPolicy.Offers(room)
            && this.AvatarObjectId == room.AvatarObjectId
            && string.Equals(this.UnitBadgeText, unitBadgeText, StringComparison.Ordinal)
            && string.Equals(this.ChannelBadgeText, ChannelBadge(room.ExternalChannel), StringComparison.Ordinal);
    }

    /// <summary>Whether the customer is not a friend of the channel account.</summary>
    [ObservableProperty]
    public partial bool IsCustomerStranger { get; set; }

    /// <summary>The words of the mark beside the name.</summary>
    [ObservableProperty]
    public partial string StrangerText { get; set; } = string.Empty;

    /// <summary>The row as a screen reader says it: the name, and the mark when there is one.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; set; } = string.Empty;

    internal void ShowStranger(bool isStranger, LocalizationService loc)
    {
        this.IsCustomerStranger = isStranger;
        this.StrangerText = isStranger ? loc.Get("CustomerStrangerPill") : string.Empty;
        this.AccessibleName = isStranger
            ? string.Format(loc.ActiveCulture, loc.Get("CustomerStrangerNameFormat"), this.Title)
            : this.Title;
    }

    private static string ChannelBadge(ChannelKind? externalChannel) => ChannelPresentationTable.For(externalChannel).BadgeText;

    internal void UpdateInPlace(
        string timestampText,
        string previewPrefix,
        string previewText,
        string draftPreviewText,
        int unreadCount,
        int mentionCount,
        bool hasPrimaryLabel = false,
        int primaryLabelColorIndex = 0,
        bool isMuted = false,
        bool isMarkedUnread = false,
        string muteText = "")
    {
        this.TimestampText = timestampText;
        this.PreviewPrefix = previewPrefix;
        this.PreviewText = previewText;
        this.DraftPreviewText = draftPreviewText;
        this.UnreadCount = unreadCount;
        this.MentionCount = mentionCount;
        this.HasPrimaryLabel = hasPrimaryLabel;
        this.PrimaryLabelColorIndex = primaryLabelColorIndex;
        this.IsMuted = isMuted;
        this.MuteText = muteText;
        this.IsMarkedUnread = isMarkedUnread;
    }
}
