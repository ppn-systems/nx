// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Conversation row in the virtualized sidebar list.
/// </summary>
public sealed partial class ConversationListItemViewModel : ObservableObject
{
    /// <summary>Initializes a new <see cref="ConversationListItemViewModel"/>.</summary>
    public ConversationListItemViewModel(
        Guid roomId,
        WorkspaceSection section,
        ConversationKind kind,
        ExternalChannelKind externalChannel,
        string title,
        string avatarInitials,
        int avatarColorIndex,
        bool isOnline,
        bool isPinned,
        bool isMuted,
        bool isOverseeReadOnly,
        string timestampText,
        string previewPrefix,
        string previewText,
        string draftPreviewText,
        int unreadCount,
        int mentionCount)
    {
        this.RoomId = roomId;
        this.Section = section;
        this.Kind = kind;
        this.ExternalChannel = externalChannel;
        this.Title = title;
        this.AvatarInitials = avatarInitials;
        this.AvatarColorIndex = avatarColorIndex;
        this.IsDirect = kind == ConversationKind.Direct;
        this.IsPublicChannel = kind == ConversationKind.PublicChannel;
        this.IsPrivateChannel = kind == ConversationKind.PrivateChannel;
        this.IsZalo = externalChannel == ExternalChannelKind.ZaloPersonal;
        this.IsMessenger = externalChannel == ExternalChannelKind.FacebookMessenger;
        this.ChannelBadgeText = this.IsZalo ? "Z" : (this.IsMessenger ? "M" : string.Empty);
        this.IsOnline = isOnline;
        this.IsPinned = isPinned;
        this.IsMuted = isMuted;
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

    /// <summary>Workspace section.</summary>
    public WorkspaceSection Section { get; }

    /// <summary>Conversation kind.</summary>
    public ConversationKind Kind { get; }

    /// <summary>External omnichannel provider.</summary>
    public ExternalChannelKind ExternalChannel { get; }

    /// <summary>Display title.</summary>
    public string Title { get; }

    /// <summary>Avatar initials.</summary>
    public string AvatarInitials { get; }

    /// <summary>Avatar color palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; }

    /// <summary>True for 1-1 direct messages.</summary>
    public bool IsDirect { get; }

    /// <summary>True for public channels.</summary>
    public bool IsPublicChannel { get; }

    /// <summary>True for private channels.</summary>
    public bool IsPrivateChannel { get; }

    /// <summary>True for Zalo personal customer conversations.</summary>
    public bool IsZalo { get; }

    /// <summary>True for Facebook Page Messenger customer conversations.</summary>
    public bool IsMessenger { get; }

    /// <summary>Single-letter channel badge (<c>Z</c> or <c>M</c>).</summary>
    public string ChannelBadgeText { get; }

    /// <summary>Whether the peer/customer is online.</summary>
    public bool IsOnline { get; }

    /// <summary>Whether this conversation is pinned.</summary>
    public bool IsPinned { get; }

    /// <summary>Whether notifications are muted.</summary>
    public bool IsMuted { get; }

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
    public partial int UnreadCount { get; set; }

    /// <summary>Direct mention count.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMention))]
    public partial int MentionCount { get; set; }

    /// <summary>Formatted unread badge (<c>99+</c> cap).</summary>
    public string UnreadBadgeText => this.UnreadCount > 99 ? "99+" : this.UnreadCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>True when unread messages exist.</summary>
    public bool HasUnread => this.UnreadCount > 0;

    /// <summary>True when direct mentions exist.</summary>
    public bool HasMention => this.MentionCount > 0;

    /// <summary>Whether this conversation is currently selected.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    internal void UpdateInPlace(
        string timestampText,
        string previewPrefix,
        string previewText,
        string draftPreviewText,
        int unreadCount,
        int mentionCount,
        bool isSelected)
    {
        this.TimestampText = timestampText;
        this.PreviewPrefix = previewPrefix;
        this.PreviewText = previewText;
        this.DraftPreviewText = draftPreviewText;
        this.UnreadCount = unreadCount;
        this.MentionCount = mentionCount;
        this.IsSelected = isSelected;
    }
}
