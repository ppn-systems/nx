// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat.Messages;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Result of <see cref="IMessageMutationStore"/> writes.
/// </summary>
/// <param name="Status">Outcome of the mutation.</param>
/// <param name="Message">The committed message row; non-null only when <paramref name="Status"/> is <see cref="MessageMutationStatus.Updated"/>.</param>
/// <param name="HiddenFrom">
/// The members the committed change must not be pushed to, read in the same transaction as the write. A recall carries no content
/// and names nobody.
/// </param>
public readonly record struct MessageMutationResult(MessageMutationStatus Status, MessageRecord? Message, MessageHiddenMembers HiddenFrom);
