// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Capabilities;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Outcome of the outbound attachment gate.</summary>
public enum OutboundContentDecision
{
    /// <summary>The channel cannot deliver this attachment or caption.</summary>
    Rejected,

    /// <summary>The attachment, with any caption, may be sent as one message.</summary>
    Accepted,

    /// <summary>The attachment may be sent, but the caption must travel as a second, ordered text message.</summary>
    AcceptedWithSplitCaption,
}

/// <summary>Pure rules deciding whether a channel can deliver an outbound attachment and its caption.</summary>
public static class OutboundContentPolicy
{
    /// <summary>Evaluates an outbound attachment against a channel's capabilities; the first matching rule wins.</summary>
    /// <param name="capabilities">What the channel can do.</param>
    /// <param name="contentType">Attachment content type.</param>
    /// <param name="sizeBytes">Attachment size in bytes.</param>
    /// <param name="bodyLength">Caption length in characters; zero when there is no caption.</param>
    /// <returns>The decision.</returns>
    public static OutboundContentDecision Evaluate(ChannelCapabilities capabilities, string? contentType, long sizeBytes, int bodyLength)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        ChannelAttachmentRule? rule = capabilities.FindAttachment(contentType);
        if (rule is null || sizeBytes > rule.MaxBytes)
        {
            return OutboundContentDecision.Rejected;
        }

        bool splitCaption = bodyLength > 0 && !rule.AllowsCaption;

        // A text part that can never be delivered must not leave the file half-sent.
        if (splitCaption && capabilities.MaxTextChars is int max && bodyLength > max)
        {
            return OutboundContentDecision.Rejected;
        }

        return splitCaption ? OutboundContentDecision.AcceptedWithSplitCaption : OutboundContentDecision.Accepted;
    }
}
