// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel.Conversations;

/// <summary>Who is in charge of a conversation: its assignees.</summary>
public interface IConversationAssignmentService
{
    /// <summary>Replaces the conversation assignees.</summary>
    Task<OpStatus> SetAssigneesAsync(
        RequestContext context,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);
}
