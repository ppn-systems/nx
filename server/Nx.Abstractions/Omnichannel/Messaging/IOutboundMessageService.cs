// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Omnichannel.Messaging;

/// <summary>Agent-authored conversation messages: replies queued for provider delivery and internal notes.</summary>
public interface IOutboundMessageService
{
    /// <summary>Sends an agent message (queues an outbound job).</summary>
    Task<AppendMessageResult> SendChannelMessageAsync(RequestContext context, SendChannelMessageCommand command, CancellationToken ct = default);

    /// <summary>Adds an internal note; never queues outbound delivery.</summary>
    Task<AppendMessageResult> AddInternalNoteAsync(
        RequestContext context,
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default);
}
