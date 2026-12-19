// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Domain.Chat;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>
/// Result of <see cref="IMessageMutationStore"/> writes.
/// </summary>
/// <param name="Status">Outcome of the mutation.</param>
/// <param name="Message">The committed message row; non-null only when <paramref name="Status"/> is <see cref="MessageMutationStatus.Updated"/>.</param>
public readonly record struct MessageMutationResult(MessageMutationStatus Status, MessageRecord? Message);
