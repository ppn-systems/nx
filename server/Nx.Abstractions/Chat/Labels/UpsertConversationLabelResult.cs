// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;
using Nx.Domain.Chat.Labels;

namespace Nx.Abstractions.Chat.Labels;

/// <summary>
/// Result of creating or updating a personal conversation label.
/// </summary>
public sealed record UpsertConversationLabelResult(OpStatus Status, ConversationLabelRecord? Label);
