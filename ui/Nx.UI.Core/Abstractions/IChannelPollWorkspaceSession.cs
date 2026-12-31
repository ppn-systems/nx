// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>The polls of a platform's groups: read, voted, ended and created only when a member asks.</summary>
public interface IChannelPollWorkspaceSession
{
    /// <summary>Raised with the conversation, the message and the poll when the stored poll changed.</summary>
    event Action<Guid, Guid, ChannelPollItem>? ChannelPollChanged;

    /// <summary>Whether the server reads the results of these polls; without it no button is offered.</summary>
    bool CanReadChannelPolls { get; }

    /// <summary>Asks for the results of the poll of one message. A new state arrives through <see cref="ChannelPollChanged"/>.</summary>
    Task<ChannelPollRefresh> RefreshChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>Whether the server sends votes, ends and creates to the platform; without it none is offered.</summary>
    bool CanActOnChannelPolls { get; }

    /// <summary>Sends the whole choice once; an empty list takes it back. Completes when the outcome is known.</summary>
    Task<ChannelPollActResult> VoteChannelPollAsync(Guid roomId, Guid messageId, int version, IReadOnlyList<int> positions, CancellationToken ct = default);

    /// <summary>Ends a poll, once. Completes when the outcome is known.</summary>
    Task<ChannelPollActResult> EndChannelPollAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>Creates a poll in the group, once. Completes when the outcome is known.</summary>
    Task<ChannelPollActResult> CreateChannelPollAsync(Guid roomId, NewChannelPoll poll, CancellationToken ct = default);

    /// <summary>The name of a colleague a poll names, or <see langword="null"/> while it is not known.</summary>
    string? ChannelPollMemberName(Guid memberId);
}
