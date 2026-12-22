// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of reading the participants of a group conversation.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="ConversationId">Requested conversation.</param>
/// <param name="GroupMemberCount">Total member count reported by the provider.</param>
/// <param name="Truncated">Whether more participants exist than were returned.</param>
/// <param name="Participants">Participants who have written in the group, newest activity first.</param>
public readonly record struct GroupParticipantsResult(
    OpStatus Status,
    Guid ConversationId,
    int GroupMemberCount,
    bool Truncated,
    IReadOnlyList<GroupParticipant> Participants);
