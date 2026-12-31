// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Omnichannel;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Outcome of reading one conversation; the summary is set only with <see cref="OpStatus.Ok"/>.</summary>
public readonly record struct GetConversationResult(OpStatus Status, ConversationSummary? Conversation);
