// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// The members of a room who may not see one message: their history is cleared up to it, or they removed it for themselves.
/// A change to the message is not pushed to them. Ids only.
/// </summary>
/// <param name="MemberIds">The members to leave out; empty when every member of the room may see the message.</param>
public sealed record MessageHiddenMembers(IReadOnlyList<MemberId> MemberIds)
{
    /// <summary>Gets the value for an event that leaves nobody out.</summary>
    public static MessageHiddenMembers Nobody { get; } = new([]);
}
