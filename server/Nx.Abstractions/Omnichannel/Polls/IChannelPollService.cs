// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Omnichannel.Polls;

/// <summary>Reads the results of a channel poll when an agent asks.</summary>
public interface IChannelPollService
{
    /// <summary>Queues one provider read of a poll, or answers with what is stored when one was asked for just now.</summary>
    Task<RefreshChannelPollResult> RefreshAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct);
}
