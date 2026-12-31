// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Board;

/// <summary>Result of a vote.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Poll">The state with the caller's choice when <paramref name="Status"/> is Ok.</param>
public sealed record PollResult(OpStatus Status, PollRecord? Poll);

/// <summary>Result of reading held polls.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Polls">The polls the caller may see.</param>
public sealed record PollListResult(OpStatus Status, IReadOnlyList<(MessageId MessageId, PollRecord Poll)> Polls);

/// <summary>Result of listing voters.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Voters">The page.</param>
/// <param name="HasMore">Whether more follow.</param>
public sealed record PollVoterListResult(OpStatus Status, IReadOnlyList<PollVoterRecord> Voters, bool HasMore);
