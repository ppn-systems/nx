// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>Polls of internal rooms. A refusal is its status; a call that got no answer throws.</summary>
public interface IPollWorkspaceSession
{
    /// <summary>Raised with the room, the message and the new state of a poll.</summary>
    event Action<Guid, Guid, PollItem>? PollChanged;

    /// <summary>Creates a poll. A retry with the same <paramref name="clientMessageId"/> makes no second one.</summary>
    Task<OpStatus> CreatePollAsync(Guid roomId, Guid clientMessageId, NewPoll poll, CancellationToken ct = default);

    /// <summary>Replaces the member's choice; a mask of zero withdraws it.</summary>
    Task<OpStatus> VotePollAsync(Guid roomId, Guid messageId, int optionMask, CancellationToken ct = default);

    /// <summary>Closes a poll.</summary>
    Task<OpStatus> ClosePollAsync(Guid roomId, Guid messageId, CancellationToken ct = default);

    /// <summary>Asks for the state of those polls; each answer is raised as <see cref="PollChanged"/>.</summary>
    Task RefreshPollsAsync(Guid roomId, IReadOnlyList<Guid> messageIds, CancellationToken ct = default);

    /// <summary>A page of the members who voted for one option of a poll that is not anonymous.</summary>
    Task<(OpStatus Status, IReadOnlyList<PollVoterItem> Voters, bool HasMore)> ListPollVotersAsync(
        Guid roomId,
        Guid messageId,
        int optionIndex,
        Guid afterMemberId,
        CancellationToken ct = default);
}
