// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of loading older history of one conversation.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="ConversationId">Conversation identifier.</param>
/// <param name="State">What the request ended in.</param>
/// <param name="CommandId">Provider fetch command created by this call; <see cref="Guid.Empty"/> unless this call created one.</param>
/// <param name="Messages">Stored older messages in ascending sequence order.</param>
public readonly record struct LoadOlderHistoryResult(
    OpStatus Status,
    Guid ConversationId,
    ConversationHistoryLoadState State,
    Guid CommandId,
    IReadOnlyList<ChannelMessageRecord> Messages);
