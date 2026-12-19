// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Domain.Chat;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>
/// Result of a reaction write: the status and, for <see cref="MessageReactionStatus.Updated"/>, the committed viewer-neutral snapshot.
/// </summary>
/// <param name="Status">Outcome.</param>
/// <param name="Message">Committed message with current aggregates; non-null only for <see cref="MessageReactionStatus.Updated"/>.</param>
public readonly record struct MessageReactionResult(MessageReactionStatus Status, MessageRecord? Message);
