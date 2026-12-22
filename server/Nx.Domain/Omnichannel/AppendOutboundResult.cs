// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel;

/// <summary>Result of appending an agent-authored outbound message.</summary>
/// <param name="Created">True when this call inserted the message; false when the client id was already used.</param>
/// <param name="Seq">Per-conversation sequence of the message.</param>
/// <param name="MessageId">Message identifier.</param>
/// <param name="JobId">Outbound job identifier, or <see langword="null"/> when none exists.</param>
public readonly record struct AppendOutboundResult(bool Created, long Seq, Guid MessageId, Guid? JobId);
