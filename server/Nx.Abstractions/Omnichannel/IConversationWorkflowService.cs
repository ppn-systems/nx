// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Conversation workflow: assignees and state.</summary>
public interface IConversationWorkflowService
{
    /// <summary>Replaces the conversation assignees.</summary>
    Task<OpStatus> SetAssigneesAsync(
        RequestContext context,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default);

    /// <summary>Sets the conversation state.</summary>
    Task<OpStatus> SetStateAsync(RequestContext context, Guid conversationId, ConversationState state, CancellationToken ct = default);
}
