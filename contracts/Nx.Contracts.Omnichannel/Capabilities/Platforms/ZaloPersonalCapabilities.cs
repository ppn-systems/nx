// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Omnichannel.Capabilities.Platforms;

/// <summary>The capability row of Zalo personal accounts and the limits it carries.</summary>
internal static class ZaloPersonalCapabilities
{
    /// <summary>Largest attachment sent to Zalo: 25 MiB. Zalo's own file limit is unknown, so this stays conservative.</summary>
    private const long MaxAttachmentBytes = 25L * 1024 * 1024;

    internal static readonly ChannelCapabilities Row = new(
        ChannelKind.ZaloPersonal,
        new RecallCapability(TimeSpan.FromHours(24)),
        null,
        [
            new ChannelAttachmentRule("image/jpeg", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("image/png", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("image/gif", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("image/webp", MaxAttachmentBytes, true),
            new ChannelAttachmentRule("application/pdf", MaxAttachmentBytes, false),
        ],
        AccountLinking.QrLogin,
        groups: true,
        friendRequests: true,
        threadMarkers: true,
        mentions: true,
        historyPaging: ChannelHistoryPaging.Group,
        externalAccountIdFormat: ExternalAccountIdFormat.Any,
        unofficialInterface: true,
        egressProxy: true,
        quotes: true,
        quoteNeedsCliMessageId: true,
        homeCountry: "VN",
        polls: true,
        receivedFriendRequests: true);
}
