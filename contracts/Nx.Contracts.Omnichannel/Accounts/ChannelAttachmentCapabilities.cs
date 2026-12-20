// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Compatibility facade over <see cref="ChannelCapabilitiesTable"/> for outbound attachment lookups. Its constants are the
/// shared limits the table rows reference, so each limit has one number. A pure lookup: no I/O, no parsing, no logging.
/// </summary>
public static class ChannelAttachmentCapabilities
{
    /// <summary>Largest attachment Zalo accepts: 25 MiB.</summary>
    public const long ZaloMaxBytes = 25L * 1024 * 1024;

    /// <summary>Largest attachment sent to Messenger: 20 MiB, deliberately below Meta's documented 25 MB.</summary>
    public const long MessengerMaxBytes = 20L * 1024 * 1024;

    /// <summary>Longest text the Messenger Send API accepts in one message; shared by the server gate, the client and the sender.</summary>
    public const int MessengerMaxTextChars = 2000;

    /// <summary>Finds the rule for <paramref name="contentType"/> on <paramref name="kind"/>, or <see langword="null"/> when it is not sendable.</summary>
    public static ChannelAttachmentRule? Find(ChannelKind kind, string? contentType)
        => ChannelCapabilitiesTable.For(kind).FindAttachment(contentType);
}
