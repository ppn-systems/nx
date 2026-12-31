// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.UI.Core.Messages;

/// <summary>
/// Everything needed to send one message, and to send it again under the same client message id, which the server
/// stores only once.
/// </summary>
/// <param name="RoomId">The room it is written in.</param>
/// <param name="ClientMessageId">The id every attempt carries.</param>
/// <param name="Body">The text.</param>
public sealed record OutgoingMessage(Guid RoomId, Guid ClientMessageId, string Body)
{
    /// <summary>The quoted message.</summary>
    public QuoteReplyPreview? Quote { get; init; }

    /// <summary>Whether it is a note the customer does not see.</summary>
    public bool IsInternalNote { get; init; }

    /// <summary>Mentioned members.</summary>
    public IReadOnlyList<Guid> MentionIds { get; init; } = [];

    /// <summary>Whether everyone is mentioned.</summary>
    public bool MentionAll { get; init; }

    /// <summary>Mentions on the customer's platform.</summary>
    public IReadOnlyList<ChannelMentionWire> ChannelMentions { get; init; } = [];

    /// <summary>A picked file to upload with the message.</summary>
    public PickedMediaFile? File { get; init; }

    /// <summary>What the row shows for the attachment.</summary>
    public ChatAttachmentPreview? Preview { get; init; }

    /// <summary>The attachment of another message that is forwarded with this one.</summary>
    public ChatAttachmentPreview? Forwarded { get; init; }
}
