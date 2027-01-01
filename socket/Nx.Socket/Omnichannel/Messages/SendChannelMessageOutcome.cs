// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel.Messages;

/// <summary>
/// Client outcome of <c>SendChannelMessage</c> or <c>AddInternalNote</c>.
/// </summary>
public sealed record SendChannelMessageOutcome(
    OpStatus Status,
    Guid MessageId,
    long Seq,
    long CreatedAtUnixMs,
    bool ReplyWindowClosed = false)
{
    /// <summary>Gets a value indicating whether the send succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
