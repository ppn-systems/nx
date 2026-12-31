// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// Presentation row for a search match inside the <c>Search in chat</c> details sub-pane.
/// </summary>
public sealed partial class RoomSearchHitViewModel
{
    private readonly Action<Guid, Guid, long> _onJump;

    /// <summary>Initializes a new <see cref="RoomSearchHitViewModel"/>.</summary>
    public RoomSearchHitViewModel(
        Guid roomId,
        Guid messageId,
        long roomSeq,
        string senderName,
        string snippet,
        string timestampText,
        Action<Guid, Guid, long> onJump)
    {
        ArgumentNullException.ThrowIfNull(senderName);
        ArgumentNullException.ThrowIfNull(onJump);
        this.RoomId = roomId;
        this.MessageId = messageId;
        this.RoomSeq = roomSeq;
        this.SenderName = senderName;
        this.Snippet = snippet;
        this.TimestampText = timestampText;
        _onJump = onJump;
    }

    /// <summary>Room the matched message belongs to.</summary>
    public Guid RoomId { get; }

    /// <summary>Matched message identifier.</summary>
    public Guid MessageId { get; }

    /// <summary>Per-room monotonic sequence of the matched message.</summary>
    public long RoomSeq { get; }

    /// <summary>Sender display name.</summary>
    public string SenderName { get; }

    /// <summary>Matched message body snippet.</summary>
    public string Snippet { get; }

    /// <summary>Formatted message timestamp.</summary>
    public string TimestampText { get; }

    /// <summary>When the matched message ends; <see langword="null"/> when never.</summary>
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    // The same hit with other words.
    internal RoomSearchHitViewModel Showing(string snippet)
        => new(this.RoomId, this.MessageId, this.RoomSeq, this.SenderName, snippet, this.TimestampText, _onJump)
        {
            ExpiresAtUtc = this.ExpiresAtUtc,
        };

    [RelayCommand]
    private void Jump() => _onJump(this.RoomId, this.MessageId, this.RoomSeq);
}
