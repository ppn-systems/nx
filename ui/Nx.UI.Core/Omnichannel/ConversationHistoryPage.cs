// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Core.Messages;

namespace Nx.UI.Core.Omnichannel;

/// <summary>
/// Result of one older-history request. <paramref name="Finished"/> is already completed unless
/// <paramref name="State"/> is <see cref="ConversationHistoryLoadState.Fetching"/>; it never faults and never stays
/// pending longer than the implementation's timeout.
/// </summary>
public sealed record ConversationHistoryPage(
    OpStatus Status,
    ConversationHistoryLoadState State,
    IReadOnlyList<ChatMessageItem> Messages,
    Task<ConversationHistoryFetchOutcome> Finished);
