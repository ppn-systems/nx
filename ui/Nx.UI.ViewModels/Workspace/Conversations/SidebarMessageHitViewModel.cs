// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>Presentation row for one message hit of the sidebar-wide search.</summary>
public sealed partial class SidebarMessageHitViewModel
{
    private readonly Action<Guid, Guid, long> _onJump;

    /// <summary>Creates the row.</summary>
    public SidebarMessageHitViewModel(
        Guid roomId,
        Guid messageId,
        long roomSeq,
        string roomTitle,
        string senderName,
        SearchSnippet snippet,
        string timestampText,
        Action<Guid, Guid, long> onJump)
    {
        ArgumentNullException.ThrowIfNull(roomTitle);
        ArgumentNullException.ThrowIfNull(senderName);
        ArgumentNullException.ThrowIfNull(timestampText);
        ArgumentNullException.ThrowIfNull(onJump);
        this.RoomId = roomId;
        this.MessageId = messageId;
        this.RoomSeq = roomSeq;
        this.RoomTitle = roomTitle;
        this.SenderName = senderName;
        this.SnippetBefore = snippet.Before;
        this.SnippetMatch = snippet.Match;
        this.SnippetAfter = snippet.After;
        this.TimestampText = timestampText;
        _onJump = onJump;
    }

    /// <summary>Room the message belongs to.</summary>
    public Guid RoomId { get; }

    /// <summary>Matched message identifier.</summary>
    public Guid MessageId { get; }

    /// <summary>Per-room monotonic sequence of the message.</summary>
    public long RoomSeq { get; }

    /// <summary>Title of the room holding the message.</summary>
    public string RoomTitle { get; }

    /// <summary>Sender display name.</summary>
    public string SenderName { get; }

    /// <summary>Snippet text before the highlighted span.</summary>
    public string SnippetBefore { get; }

    /// <summary>Highlighted span (original accents).</summary>
    public string SnippetMatch { get; }

    /// <summary>Snippet text after the highlighted span.</summary>
    public string SnippetAfter { get; }

    /// <summary>Relative timestamp text.</summary>
    public string TimestampText { get; }

    // The same hit with other words.
    internal SidebarMessageHitViewModel Showing(SearchSnippet snippet)
        => new(this.RoomId, this.MessageId, this.RoomSeq, this.RoomTitle, this.SenderName, snippet, this.TimestampText, _onJump);

    [RelayCommand]
    private void Jump() => _onJump(this.RoomId, this.MessageId, this.RoomSeq);
}
