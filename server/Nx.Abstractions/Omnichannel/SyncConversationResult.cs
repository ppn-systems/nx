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
/// <param name="HeadSeq">The conversation head sequence.</param>
/// <param name="HasMore">Whether more messages exist beyond the returned page.</param>
/// <param name="Messages">Messages with <c>seq &gt; afterSeq</c> in ascending order.</param>
public readonly record struct SyncConversationResult(
    OpStatus Status,
    Guid ConversationId,
    long HeadSeq,
    bool HasMore,
    IReadOnlyList<ChannelMessageRecord> Messages);
