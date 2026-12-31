// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>One marker change read from the provider that is to be written to a conversation.</summary>
/// <param name="ConversationId">The conversation identifier.</param>
/// <param name="Change">The change.</param>
public sealed record ConversationMarkerPulledChange(Guid ConversationId, ConversationMarkerChange Change);
