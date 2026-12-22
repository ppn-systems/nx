// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;

namespace Nx.UI.Core.Channels;

/// <summary>Outcome of <see cref="ChannelContentGate.Evaluate"/>.</summary>
public enum ChannelContentVerdict
{
    /// <summary>The file may be sent.</summary>
    Accepted,

    /// <summary>The platform does not accept this content type (or the room is not a channel room).</summary>
    TypeNotAccepted,

    /// <summary>The file is larger than the platform allows.</summary>
    TooLarge,

    /// <summary>The caption would travel as its own text part and exceeds the platform text cap.</summary>
    CaptionUndeliverable,
}

/// <summary>
/// Client mirror of the server's <c>OutboundContentPolicy.Evaluate</c>, driven by <see cref="ChannelCapabilitiesTable"/>. It
/// only decides what the composer offers; the server stays authoritative.
/// </summary>
public static class ChannelContentGate
{
    /// <summary>Decides whether a file with an optional caption may be sent to <paramref name="channel"/>.</summary>
    /// <param name="channel">The channel kind, or <see langword="null"/> for internal chat.</param>
    /// <param name="contentType">The file content type.</param>
    /// <param name="sizeBytes">The file size in bytes.</param>
    /// <param name="captionLength">The caption length in characters.</param>
    /// <returns>The verdict.</returns>
    public static ChannelContentVerdict Evaluate(ChannelKind? channel, string? contentType, long sizeBytes, int captionLength)
    {
        if (channel is not ChannelKind kind)
        {
            return ChannelContentVerdict.TypeNotAccepted;
        }

        ChannelCapabilities caps = ChannelCapabilitiesTable.For(kind);
        ChannelAttachmentRule? rule = caps.FindAttachment(contentType);
        if (rule is null)
        {
            return ChannelContentVerdict.TypeNotAccepted;
        }

        if (sizeBytes > rule.MaxBytes)
        {
            return ChannelContentVerdict.TooLarge;
        }

        if (captionLength > 0 && !rule.AllowsCaption && caps.MaxTextChars is int max && captionLength > max)
        {
            return ChannelContentVerdict.CaptionUndeliverable;
        }

        return ChannelContentVerdict.Accepted;
    }
}
