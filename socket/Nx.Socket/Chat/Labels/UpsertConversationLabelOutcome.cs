// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;

namespace Nx.Socket.Chat.Labels;

/// <summary>
/// Outcome returned by <c>UpsertConversationLabel</c>.
/// </summary>
public sealed record UpsertConversationLabelOutcome(
    OpStatus Status,
    ConversationLabelSnapshot? Label);
