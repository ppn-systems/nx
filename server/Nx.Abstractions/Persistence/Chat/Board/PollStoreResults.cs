// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Board;

/// <summary>Outcome of a poll store operation.</summary>
public enum PollStoreStatus
{
    /// <summary>The change was committed, or the read answered.</summary>
    Updated = 0,

    /// <summary>Nothing had to change.</summary>
    NoOp = 1,

    /// <summary>No such poll that the member may see.</summary>
    NotFound = 2,

    /// <summary>The poll or its room is closed.</summary>
    Closed = 3,

    /// <summary>The choice does not fit the poll.</summary>
    Invalid = 4,

    /// <summary>The member may not do this.</summary>
    Forbidden = 5,
}

/// <summary>Result of a vote.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Poll">The state with the voter's choice after an accepted or unchanged vote.</param>
public sealed record PollVoteResult(PollStoreStatus Status, PollRecord? Poll);

/// <summary>Result of closing a poll.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Message">The message snapshot with its poll when the close was committed.</param>
/// <param name="HiddenFrom">Members who may not see the message.</param>
public sealed record PollCloseResult(PollStoreStatus Status, MessageRecord? Message, MessageHiddenMembers HiddenFrom);

/// <summary>The counts of a poll as pushed to its room.</summary>
/// <param name="Poll">The state without a viewer's choice.</param>
/// <param name="HiddenFrom">Members who may not see the message.</param>
public sealed record PollSnapshot(PollRecord Poll, MessageHiddenMembers HiddenFrom);

/// <summary>One member who voted for an option.</summary>
/// <param name="MemberId">Voter.</param>
/// <param name="DisplayName">Display name, empty when erased.</param>
/// <param name="Erased">Whether the member's personal data was erased.</param>
public sealed record PollVoterRecord(MemberId MemberId, string DisplayName, bool Erased);

/// <summary>One page of voters.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Voters">Voters in member id order.</param>
/// <param name="HasMore">Whether more follow.</param>
public sealed record PollVoterPage(PollStoreStatus Status, IReadOnlyList<PollVoterRecord> Voters, bool HasMore);
