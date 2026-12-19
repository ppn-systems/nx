// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Omnichannel;

/// <summary>An agent reply to a customer conversation.</summary>
/// <param name="ConversationId">The target conversation.</param>
/// <param name="ClientMessageId">Client-generated idempotency id.</param>
/// <param name="Body">Message text (trimmed, 1–4000 characters).</param>
/// <param name="AttachmentObjectId">Optional image object the organization already holds, or <see cref="Guid.Empty"/>.</param>
/// <param name="QuotedMessageId">Message of the same conversation to quote, or <see cref="Guid.Empty"/>.</param>
public sealed record SendChannelMessageCommand(Guid ConversationId, Guid ClientMessageId, string Body, Guid AttachmentObjectId, Guid QuotedMessageId = default);
