// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>
/// What a room message loses when its content is removed, by a recall or by the retention purge. A new content column of
/// <c>message</c> goes here.
/// </summary>
internal static class MessageBlankingSqlColumns
{
    internal const string BlankedContent = """
        body = NULL,
        attachment_object_id = NULL,
        attachment_file_name = '',
        attachment_content_type = '',
        attachment_size_bytes = 0,
        attachment_width = 0,
        attachment_height = 0,
        attachment_count = 0
        """;
}
