// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using CommunityToolkit.Mvvm.Input;

namespace Nx.UI.ViewModels.Workspace;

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
        string roomTitle,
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
        this.RoomTitle = roomTitle ?? string.Empty;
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

    /// <summary>Title of the room the hit belongs to; shown for all-chats results.</summary>
    public string RoomTitle { get; }

    /// <summary>Sender display name.</summary>
    public string SenderName { get; }

    /// <summary>Matched message body snippet.</summary>
    public string Snippet { get; }

    /// <summary>Formatted message timestamp.</summary>
    public string TimestampText { get; }

    /// <summary>Creation time of the matched message; the keyset cursor of the next page.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }

    [RelayCommand]
    private void Jump() => _onJump(this.RoomId, this.MessageId, this.RoomSeq);
}
