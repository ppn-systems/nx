// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Chat.Rooms;

/// <summary>What a room list preview shows for a message that has an attachment and no text.</summary>
public enum LastMessageAttachmentKind : byte
{
    /// <summary>The message has no attachment.</summary>
    None = 0,

    /// <summary>An image.</summary>
    Image = 1,

    /// <summary>A video.</summary>
    Video = 2,

    /// <summary>Any other file.</summary>
    File = 3,

    /// <summary>A picture that an administrator removed.</summary>
    RemovedPicture = 4,

    /// <summary>Any other file that an administrator removed.</summary>
    RemovedFile = 5,
}
