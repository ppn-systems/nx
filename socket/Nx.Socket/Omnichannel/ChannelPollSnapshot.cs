// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Polls;

namespace Nx.Socket.Omnichannel;

/// <summary>One option of a provider poll, as last read.</summary>
public sealed record ChannelPollOptionSnapshot(string Text, int Votes, bool Chosen);

/// <summary>The poll of a channel message; it names no voter. <see cref="Options"/> is empty until the results were read.</summary>
public sealed record ChannelPollSnapshot(
    IReadOnlyList<ChannelPollOptionSnapshot> Options,
    bool OptionsCut,
    bool Multiple,
    bool Anonymous,
    bool ResultHidden,
    bool IsOwn,
    bool IsClosed,
    bool IsOutdated,
    long ClosesAtUnixMs,
    long RefreshedAtUnixMs,
    int Version,
    Guid CreatedByMemberId = default,
    Guid LastVoteMemberId = default,
    long LastVoteAtUnixMs = 0);

/// <summary>The answer to a vote; <see cref="Poll"/> is set when the poll had changed since it was shown.</summary>
public sealed record VoteChannelPollOutcome(OpStatus Status, ChannelPollSnapshot? Poll);

/// <summary>Where an act this member asked for stands.</summary>
public sealed record ChannelPollActionOutcome(OpStatus Status, ChannelPollActionKind Kind, ChannelPollActionStatus ActionStatus);

/// <summary>A vote, an end or a create this member asked for has finished.</summary>
public sealed record ChannelPollActionFinishedSnapshot(Guid ClientRequestId, ChannelPollActionKind Kind, ChannelPollActionStatus Outcome);

/// <summary>The answer to a request for a poll's results; <see cref="Poll"/> is what the server holds now.</summary>
public sealed record RefreshChannelPollOutcome(OpStatus Status, Guid CommandId, ChannelPollSnapshot? Poll)
{
    /// <summary>Whether the server accepted the request.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>The stored poll of a message changed.</summary>
public sealed record ChannelPollChangedSnapshot(Guid ConversationId, Guid MessageId, ChannelPollSnapshot Poll);

/// <summary>A read this member asked for has finished.</summary>
public sealed record ChannelPollReadFinishedSnapshot(Guid CommandId, ChannelPollReadOutcome Outcome);
