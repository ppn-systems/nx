// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat.Messages;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Result of <see cref="IRoomTimelineStore.AppendMessageAsync"/>.
/// </summary>
public sealed record ChatStoreAppendResult
{
    /// <summary>Transaction outcome status.</summary>
    public required ChatStoreAppendStatus Status { get; init; }

    /// <summary>Committed or idempotently matched message when <see cref="Status"/> is <see cref="ChatStoreAppendStatus.Appended"/> or <see cref="ChatStoreAppendStatus.Duplicate"/>.</summary>
    public MessageRecord? Message { get; init; }
}
