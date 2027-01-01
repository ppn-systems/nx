// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>Request JSON of a <c>ReadConversationPoll</c> connector command: ids only.</summary>
/// <param name="ProviderPollId">Provider poll id.</param>
/// <param name="ConversationId">Conversation of the poll.</param>
/// <param name="Seq">Sequence of the poll's message.</param>
public sealed record PollReadRequest(long ProviderPollId, Guid ConversationId, long Seq);
