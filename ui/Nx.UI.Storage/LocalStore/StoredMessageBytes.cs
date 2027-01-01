// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Messages;

namespace Nx.UI.Storage.LocalStore;

/// <summary>Image bytes are never kept by a local store; they belong to the media cache.</summary>
internal static class StoredMessageBytes
{
    public static ChatMessageItem Strip(ChatMessageItem item)
        => item.Attachment is { ImageBytes: not null } attachment
            ? item with { Attachment = attachment with { ImageBytes = null } }
            : item;
}
