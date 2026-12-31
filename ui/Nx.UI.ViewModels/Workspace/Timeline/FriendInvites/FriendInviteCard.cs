// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;

/// <summary>Everything the line and the card of a received friend request show.</summary>
public sealed record FriendInviteCard(
    string Line,
    string Title,
    string Name,
    string Initials,
    int ColorIndex,
    byte[]? Picture,
    string StateText,
    string NoticeText,
    bool ShowsButtons,
    bool ShowsClose,
    bool CanPress,
    string AcceptText,
    string DeclineText,
    string CloseText,
    string AcceptName,
    string DeclineName)
{
    /// <summary>Whether there is a second line: why nothing can be pressed, or what came of a press.</summary>
    public bool HasNotice => this.NoticeText.Length > 0;
}
