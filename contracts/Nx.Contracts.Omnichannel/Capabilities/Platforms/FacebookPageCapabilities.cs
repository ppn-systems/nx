// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Omnichannel.Capabilities.Platforms;

/// <summary>The capability row of Facebook Page Messenger and the limits it carries.</summary>
internal static class FacebookPageCapabilities
{
    /// <summary>Largest attachment sent to Messenger: 20 MiB, deliberately below Meta's documented 25 MB.</summary>
    private const long MaxAttachmentBytes = 20L * 1024 * 1024;

    /// <summary>Longest text the Messenger Send API accepts in one message.</summary>
    private const int MaxTextChars = 2000;

    internal static readonly ChannelCapabilities Row = new(
        ChannelKind.FacebookPage,
        null,
        MaxTextChars,
        [
            new ChannelAttachmentRule("image/jpeg", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("image/png", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("image/gif", MaxAttachmentBytes, false),
            new ChannelAttachmentRule("application/pdf", MaxAttachmentBytes, false),
        ],
        AccountLinking.AccessToken,
        groups: false,
        friendRequests: false,
        threadMarkers: false,
        mentions: false,
        historyPaging: ChannelHistoryPaging.None,
        externalAccountIdFormat: ExternalAccountIdFormat.Digits,
        unofficialInterface: false,
        replyWindow: TimeSpan.FromHours(24),
        quotes: true,
        polls: false);
}
