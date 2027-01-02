// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>What can be done with a shared-media row. One object serves every row of the lists.</summary>
public sealed class SharedMediaRowActions
{
    /// <summary>Scrolls the conversation to a message (message id).</summary>
    public required Action<Guid> JumpToMessage { get; init; }

    /// <summary>Downloads an attachment (object id, file name); false when it failed.</summary>
    public required Func<Guid, string, Task<bool>> Download { get; init; }

    /// <summary>Opens the photo viewer on the image of a message (message id).</summary>
    public Action<Guid>? OpenImagePreview { get; init; }

    /// <summary>Opens a link outside the application (URL).</summary>
    public Action<string>? OpenExternalLink { get; init; }

    /// <summary>Asked each time: true while the room blocks sharing.</summary>
    public Func<bool>? IsSharingBlocked { get; init; }

    /// <summary>Asked each time: the room of the rows, whose rules decide what a row offers beside reading.</summary>
    public Func<ConversationRoomItem?>? ActiveRoom { get; init; }

    /// <summary>Asked each time: true when this device holds the file of a row (message id, object id).</summary>
    public Func<Guid, Guid, bool>? IsFileHeld { get; init; }

    /// <summary>The entries of the context menu (null when none are wired).</summary>
    public SharedMediaItemActions? Items { get; init; }

    /// <summary>Told after a row was checked or unchecked.</summary>
    public Action<SharedMediaEntryViewModel>? SelectionToggled { get; init; }
}
