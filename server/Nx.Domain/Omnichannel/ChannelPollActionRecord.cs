// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel;

/// <summary>One row of the ledger of poll acts. Its id is also the id of the connector command. It holds no question, option or choice.</summary>
public sealed record ChannelPollActionRecord
{
    /// <summary>Owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Id of the act and of its command.</summary>
    public required Guid Id { get; init; }

    /// <summary>Channel account that acts.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>Group conversation.</summary>
    public required Guid ConversationId { get; init; }

    /// <summary>Sequence of the poll's message; <see langword="null"/> for a create.</summary>
    public long? PollSeq { get; init; }

    /// <summary>The client's id of the request.</summary>
    public required Guid ClientRequestId { get; init; }

    /// <summary>What was asked for.</summary>
    public required ChannelPollActionKind Kind { get; init; }

    /// <summary>Where it stands.</summary>
    public ChannelPollActionStatus Status { get; init; }

    /// <summary>Who asked.</summary>
    public required MemberId RequestedByMemberId { get; init; }

    /// <summary>Id of the poll a create answered with.</summary>
    public long? ProviderPollId { get; init; }

    /// <summary>When the connector was about to send the act, or <see langword="null"/> when nothing left.</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>When it was asked for.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>When the row last changed.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}
