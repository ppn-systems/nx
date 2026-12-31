// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Domain.Chat.Messages;

namespace Nx.Abstractions.Persistence.Chat.Messages;

/// <summary>
/// Result of a committed <see cref="IMessagePinStore"/> write.
/// </summary>
/// <param name="Message">The committed message row.</param>
/// <param name="HiddenFrom">The members who may not see the message, read in the same transaction.</param>
public sealed record MessagePinResult(MessageRecord Message, MessageHiddenMembers HiddenFrom);
