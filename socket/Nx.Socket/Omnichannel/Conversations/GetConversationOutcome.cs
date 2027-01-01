// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>Client outcome of <c>GetConversation</c>; the conversation is set only with <see cref="OpStatus.Ok"/>.</summary>
public sealed record GetConversationOutcome(OpStatus Status, ConversationSnapshot? Conversation);
