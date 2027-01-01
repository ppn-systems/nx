// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Messages;

namespace Nx.Shell.Platform.Files;

/// <summary>The limits of what the file picker reads into memory. The server stays the authority on the attachment cap.</summary>
internal static class FilePickerLimits
{
    /// <summary>Largest picked file, and largest packed folder, in bytes.</summary>
    public const long MaxFileBytes = ChatAttachmentPreview.MaxChatAttachmentBytes;

    /// <summary>Most files one packed folder may hold.</summary>
    public const int MaxFolderFiles = 200;
}
