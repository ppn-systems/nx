// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Socket.Chat;

/// <summary>
/// Client outcome of <c>SendMessage</c>.
/// </summary>
public sealed record SendMessageOutcome(
    OpStatus Status,
    Guid RoomId,
    Guid ClientMessageId,
    Guid MessageId,
    long RoomSeq,
    long CreatedAtUnixMs)
{
    /// <summary>Gets a value indicating whether the message was durably committed.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
