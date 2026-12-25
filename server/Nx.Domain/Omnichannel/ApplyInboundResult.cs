// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Domain.Omnichannel;

/// <summary>Result of applying one inbound provider message.</summary>
/// <param name="Created">True when this call inserted the message; false on a replay.</param>
/// <param name="ConversationId">Conversation the message belongs to.</param>
/// <param name="Seq">Per-conversation sequence of the message.</param>
/// <param name="MessageId">Message identifier.</param>
/// <param name="Placement">Whether the row was appended or prepended before everything stored (a prepended row has no derived effects).</param>
/// <param name="ContactChanged">True when this call changed the contact's detected phone, or its name in a conversation that already existed (publish a contact change after commit).</param>
/// <param name="Kind">Kind of the conversation the message belongs to.</param>
/// <param name="FromAccount">True when the connected account itself wrote the message; such a message is never distributed.</param>
/// <param name="ClearedAssignees">The assignees this message took off a resolved conversation it reopened; <see langword="null"/> when it took none off.</param>
public readonly record struct ApplyInboundResult(bool Created, Guid ConversationId, long Seq, Guid MessageId, InboundPlacement Placement, bool ContactChanged = false, ChannelConversationKind Kind = ChannelConversationKind.Direct, bool FromAccount = false, IReadOnlyList<Guid>? ClearedAssignees = null);
