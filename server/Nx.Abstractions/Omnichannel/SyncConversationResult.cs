// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of synchronizing one conversation's messages.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="ConversationId">The conversation.</param>
/// <param name="Cursor">The change cursor the client stands at once it has applied <paramref name="Messages"/>.</param>
/// <param name="HasMore">Whether more messages exist beyond the returned page.</param>
/// <param name="Messages">Changed messages in cursor order; for a cursor of <c>0</c>, the newest page in sequence order.</param>
public readonly record struct SyncConversationResult(
    OpStatus Status,
    Guid ConversationId,
    long Cursor,
    bool HasMore,
    IReadOnlyList<ChannelMessageRecord> Messages);
