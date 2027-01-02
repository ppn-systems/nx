// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel.Messaging;

/// <summary>Provider-visible message actions and read position: reaction and mark-read.</summary>
public interface IChannelMessageActionService
{
    /// <summary>Applies the caller's reaction to a message through the provider.</summary>
    Task<OpStatus> SetChannelMessageReactionAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        Nx.Contracts.Omnichannel.Messages.Reaction reaction,
        CancellationToken ct = default);

    /// <summary>Recalls an agent-sent message on the provider for both sides.</summary>
    Task<OpStatus> RecallMessageAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Advances the caller's read position.</summary>
    Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default);
}
