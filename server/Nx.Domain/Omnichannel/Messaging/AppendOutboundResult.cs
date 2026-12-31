// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Result of appending an agent-authored outbound message.</summary>
/// <param name="Created">True when this call inserted the message; false when the client id was already used.</param>
/// <param name="Seq">Per-conversation sequence of the message.</param>
/// <param name="MessageId">Message identifier.</param>
/// <param name="JobId">Outbound job identifier, or <see langword="null"/> when none exists.</param>
/// <param name="AttachmentUnavailable">
/// True when the file was deleted or queued for deletion after it was checked: nothing was stored and the other values are empty.
/// </param>
public readonly record struct AppendOutboundResult(bool Created, long Seq, Guid MessageId, Guid? JobId, bool AttachmentUnavailable = false);
