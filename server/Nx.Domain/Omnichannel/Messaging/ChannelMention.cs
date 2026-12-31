// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>
/// One outbound @mention: a provider user addressed by a span of the message body.
/// </summary>
/// <param name="ProviderUserId">Provider user identifier of the person addressed (personal data).</param>
/// <param name="Offset">Zero-based UTF-16 index in the body where the span starts.</param>
/// <param name="Length">Length of the span in UTF-16 chars.</param>
public sealed record ChannelMention(string ProviderUserId, int Offset, int Length);
