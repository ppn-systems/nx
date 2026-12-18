// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Provider-visible message actions and read position: recall, reaction, typing and mark-read.</summary>
public interface IMessageActionService
{
    /// <summary>
    /// Recalls an outbound message sent from Nx. Only the original sender or a member with the assign permission may recall,
    /// only while the message is delivered and within 24 hours. Idempotent once recalled.
    /// </summary>
    Task<OpStatus> RecallMessageAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Applies the caller's reaction to a message through the provider.</summary>
    Task<OpStatus> ReactMessageAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        Nx.Contracts.Omnichannel.Reaction reaction,
        CancellationToken ct = default);

    /// <summary>Signals "typing" to the customer; throttled and dropped silently, never queued durably.</summary>
    Task<OpStatus> SendTypingAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);

    /// <summary>Advances the caller's read position.</summary>
    Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default);
}
