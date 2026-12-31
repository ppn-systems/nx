// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Abstractions.Omnichannel.Messaging;

/// <summary>An agent reply to a customer conversation.</summary>
/// <param name="ConversationId">The target conversation.</param>
/// <param name="ClientMessageId">Client-generated idempotency id.</param>
/// <param name="Body">Message text (trimmed, 1–4000 characters).</param>
/// <param name="AttachmentObjectId">Optional image object the organization already holds, or <see cref="Guid.Empty"/>.</param>
/// <param name="QuotedMessageId">Message of the same conversation to quote, or <see cref="Guid.Empty"/>.</param>
/// <param name="Mentions">Outbound @mentions over <paramref name="Body"/>; empty for a message that mentions nobody.</param>
public sealed record SendChannelMessageCommand(Guid ConversationId, Guid ClientMessageId, string Body, Guid AttachmentObjectId, Guid QuotedMessageId, IReadOnlyList<ChannelMention> Mentions);
