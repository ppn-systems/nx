// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Omnichannel.Polls;

namespace Nx.Abstractions.Omnichannel.Polls;

/// <summary>Result of asking for a vote.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Poll">The poll as stored now, for <see cref="OpStatus.Stale"/> only.</param>
public readonly record struct VoteChannelPollResult(OpStatus Status, ChannelPollRecord? Poll = null);

/// <summary>Where an act the caller asked for stands.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Kind">What was asked for.</param>
/// <param name="ActionStatus">Where it stands.</param>
public readonly record struct ChannelPollActionResult(OpStatus Status, ChannelPollActionKind Kind = default, ChannelPollActionStatus ActionStatus = default);

/// <summary>Queues the votes, ends and creates of channel polls that agents ask for, one act for one request.</summary>
public interface IChannelPollActionService
{
    /// <summary>Queues a vote that sets the whole choice of the connected account.</summary>
    Task<VoteChannelPollResult> VoteAsync(
        RequestContext context,
        Guid clientRequestId,
        Guid conversationId,
        Guid messageId,
        int version,
        IReadOnlyList<int> positions,
        CancellationToken ct);

    /// <summary>Queues the end of a poll of the connected account.</summary>
    Task<OpStatus> EndAsync(RequestContext context, Guid clientRequestId, Guid conversationId, Guid messageId, CancellationToken ct);

    /// <summary>Queues the creation of a poll in a group.</summary>
    Task<OpStatus> CreateAsync(
        RequestContext context,
        Guid clientRequestId,
        Guid conversationId,
        string question,
        IReadOnlyList<string> options,
        bool multiple,
        bool anonymous,
        CancellationToken ct);

    /// <summary>Where the act the caller asked for under a request id stands.</summary>
    Task<ChannelPollActionResult> GetAsync(RequestContext context, Guid clientRequestId, CancellationToken ct);
}
