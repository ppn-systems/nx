// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Omnichannel.Conversations;

/// <summary>
/// Sets the pin, mute and manual-unread markers of a conversation. The marker is shared by every staff member of the channel
/// account, so the caller needs assignment rights or must be the appointed manager of the conversation's account.
/// </summary>
public interface IConversationMarkerService
{
    /// <summary>Records one marker change and tells the conversation audience.</summary>
    Task<OpStatus> SetMarkerAsync(RequestContext context, Guid conversationId, ConversationMarkerChange change, CancellationToken ct = default);
}
