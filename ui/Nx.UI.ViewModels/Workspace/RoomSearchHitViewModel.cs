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
    private readonly Action<Guid> _onJump;

    /// <summary>Initializes a new <see cref="RoomSearchHitViewModel"/>.</summary>
    public RoomSearchHitViewModel(
        Guid messageId,
        string senderName,
        string snippet,
        string timestampText,
        Action<Guid> onJump)
    {
        ArgumentNullException.ThrowIfNull(senderName);
        this.MessageId = messageId;
        this.SenderName = senderName;
        this.Snippet = snippet;
        this.TimestampText = timestampText;
        _onJump = onJump;
    }

    /// <summary>Matched message identifier.</summary>
    public Guid MessageId { get; }

    /// <summary>Sender display name.</summary>
    public string SenderName { get; }

    /// <summary>Matched message body snippet.</summary>
    public string Snippet { get; }

    /// <summary>Formatted message timestamp.</summary>
    public string TimestampText { get; }

    [RelayCommand]
    private void Jump() => _onJump(this.MessageId);
}
