// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Abstractions.Omnichannel.Conversations;

/// <summary>Result of synchronizing the caller's conversation list.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Conversations">Recent conversations with the caller's read position.</param>
public readonly record struct SyncConversationsResult(OpStatus Status, IReadOnlyList<ConversationSummary> Conversations);
