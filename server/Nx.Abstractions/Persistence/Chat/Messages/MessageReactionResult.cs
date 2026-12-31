// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat.Messages;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Result of a reaction write: the status and, for <see cref="MessageReactionStatus.Updated"/>, the committed viewer-neutral snapshot.
/// </summary>
/// <param name="Status">Outcome.</param>
/// <param name="Message">Committed message with current aggregates; non-null only for <see cref="MessageReactionStatus.Updated"/>.</param>
/// <param name="HiddenFrom">The members the committed change must not be pushed to, read in the same transaction as the write.</param>
public readonly record struct MessageReactionResult(MessageReactionStatus Status, MessageRecord? Message, MessageHiddenMembers HiddenFrom);
