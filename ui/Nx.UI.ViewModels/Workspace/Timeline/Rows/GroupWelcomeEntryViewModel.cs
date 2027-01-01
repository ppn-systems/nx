// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Timeline.Rows;

/// <summary>
/// Scrollable welcome card rendered at the very top of a group or channel timeline.
/// </summary>
public sealed partial class GroupWelcomeEntryViewModel : TimelineEntryViewModel
{
    /// <summary>Initializes a new <see cref="GroupWelcomeEntryViewModel"/>.</summary>
    public GroupWelcomeEntryViewModel(
        string title,
        string initials,
        int colorIndex,
        byte[]? avatarBytes,
        string invitePrompt,
        string mentionPrompt,
        string replyPrompt,
        Action? openInviteMembers = null)
    {
        this.Title = title;
        this.Initials = initials;
        this.ColorIndex = colorIndex;
        this.AvatarBytes = avatarBytes;
        this.InvitePrompt = invitePrompt;
        this.MentionPrompt = mentionPrompt;
        this.ReplyPrompt = replyPrompt;
        this.AccessibleName = string.Join(". ", title, mentionPrompt, replyPrompt);
        this.InviteCommand = openInviteMembers is not null ? new RelayCommand(openInviteMembers) : null;
    }

    /// <summary>Group or channel display title.</summary>
    public string Title { get; }

    /// <summary>Avatar fallback initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>Optional S3-backed avatar image bytes.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Localized invite-colleagues tip.</summary>
    public string InvitePrompt { get; }

    /// <summary>Localized mention-member tip.</summary>
    public string MentionPrompt { get; }

    /// <summary>Localized quote-reply tip.</summary>
    public string ReplyPrompt { get; }

    /// <summary>The card's words as a screen reader says them; the invitation is a button of its own.</summary>
    public string AccessibleName { get; }

    /// <summary>Optional command that opens the Add Members dialog.</summary>
    public IRelayCommand? InviteCommand { get; }
}
